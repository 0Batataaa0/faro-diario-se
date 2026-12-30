using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text.Json;
using FaroDiarioSE.Core.Models;

namespace FaroDiarioSE.Core.Services;

public sealed class IoseApiClient : IDisposable
{
    public const string BaseUrl = "https://iose.se.gov.br";

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public IoseApiClient(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.All
            };
            _http = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(45)
            };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "FaroDiarioSE/1.0 (+https://github.com/0Batataaa0/faro-diario-se)");
            _ownsHttpClient = true;
        }
    }

    public async Task<List<EditionInfo>> GetEditionsByDateAsync(DateOnly date, CancellationToken ct = default)
    {
        var url = $"{BaseUrl}/apifront/portal/edicoes/edicoes_from_data/{date:yyyy-MM-dd}.json";
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var payload = JsonSerializer.Deserialize<EditionsByDateResponse>(json, JsonOptions);

        if (payload is null || payload.Erro || payload.Itens is null || payload.Itens.Count == 0)
            return new List<EditionInfo>();

        var result = new List<EditionInfo>();
        foreach (var item in payload.Itens)
        {
            var id = ReadInt(item.Id);
            if (id <= 0)
                continue;

            var pages = ReadInt(item.Paginas);
            var number = ReadString(item.Numero);
            var supplement = ReadSupplement(item.Suplemento, item.SuplementoNome);
            var dateStr = !string.IsNullOrWhiteSpace(item.Data) ? item.Data : date.ToString("dd/MM/yyyy");

            result.Add(new EditionInfo
            {
                Id = id,
                Date = date,
                DateFormatted = dateStr,
                SupplementLabel = supplement,
                Number = number,
                EditionTypeName = string.IsNullOrWhiteSpace(item.TipoEdicaoNome)
                    ? "Diário Oficial do Estado de Sergipe"
                    : item.TipoEdicaoNome.Trim(),
                PageCount = pages
            });
        }

        return result
            .OrderBy(e => e.IsSupplement ? 1 : 0)
            .ThenBy(e => e.Id)
            .ToList();
    }

    public Task<List<EditionInfo>> GetEditionsByMonthAsync(
        int year,
        int month,
        IProgress<(int CheckedDays, int TotalDays, int FoundEditions)>? progress = null,
        CancellationToken ct = default)
    {
        var start = new DateOnly(year, month, 1);
        var end = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (end > today)
            end = today;

        return GetEditionsByDateRangeAsync(start, end, progress, ct);
    }

    public Task<List<EditionInfo>> GetEditionsByYearAsync(
        int year,
        IProgress<(int CheckedDays, int TotalDays, int FoundEditions)>? progress = null,
        CancellationToken ct = default)
    {
        var start = new DateOnly(year, 1, 1);
        var end = new DateOnly(year, 12, 31);
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (end > today)
            end = today;

        return GetEditionsByDateRangeAsync(start, end, progress, ct);
    }

    public async Task<List<EditionInfo>> GetEditionsByDateRangeAsync(
        DateOnly startDate,
        DateOnly endDate,
        IProgress<(int CheckedDays, int TotalDays, int FoundEditions)>? progress = null,
        CancellationToken ct = default)
    {
        if (endDate < startDate)
            return new List<EditionInfo>();

        var dates = new List<DateOnly>();
        for (var d = startDate; d <= endDate; d = d.AddDays(1))
            dates.Add(d);

        int totalDays = dates.Count;
        int checkedDays = 0;
        var foundBag = new System.Collections.Concurrent.ConcurrentBag<EditionInfo>();
        using var semaphore = new SemaphoreSlim(8);

        var tasks = dates.Select(async date =>
        {
            await semaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                try
                {
                    var dayEditions = await GetEditionsByDateAsync(date, ct).ConfigureAwait(false);
                    foreach (var ed in dayEditions)
                        foundBag.Add(ed);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Skip transient single-day lookup failure while scanning a range
                }

                int done = Interlocked.Increment(ref checkedDays);
                if (done == totalDays || done % 3 == 0 || totalDays <= 31)
                {
                    progress?.Report((done, totalDays, foundBag.Count));
                }
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        return foundBag
            .GroupBy(e => e.Id)
            .Select(g => g.First())
            .OrderBy(e => e.Date)
            .ThenBy(e => e.IsSupplement ? 1 : 0)
            .ThenBy(e => e.Id)
            .ToList();
    }

    public async Task<DateOnly?> GetLatestAvailableDateAsync(CancellationToken ct = default)
    {
        var url = $"{BaseUrl}/apifront/portal/edicoes/ultimas_edicoes.json?subtheme=false";
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var payload = JsonSerializer.Deserialize<EditionsByDateResponse>(json, JsonOptions);

        var firstDate = payload?.Itens?.FirstOrDefault()?.Data;
        if (!string.IsNullOrWhiteSpace(firstDate) &&
            DateOnly.TryParseExact(firstDate.Trim(), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    public async Task<List<EditionPageLink>> GetEditionPagesAsync(int editionId, CancellationToken ct = default)
    {
        var url = $"{BaseUrl}/apifront/portal/edicoes/edicao_imagens/{editionId}";
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var payload = JsonSerializer.Deserialize<EditionImagesResponse>(json, JsonOptions);

        if (payload is null || payload.Erro || payload.Itens is null)
            return new List<EditionPageLink>();

        return payload.Itens
            .Select(i => new EditionPageLink
            {
                EditionId = editionId,
                PageNumber = ReadInt(i.Pagina),
                RelativeLink = i.Link ?? $"/apifront/portal/edicoes/imagem_diario/{editionId}/{ReadInt(i.Pagina)}"
            })
            .Where(p => p.PageNumber > 0)
            .OrderBy(p => p.PageNumber)
            .ToList();
    }

    public async Task<DownloadedPageImage> DownloadPageImageAsync(
        int editionId,
        int pageNumber,
        bool highResolution = true,
        CancellationToken ct = default)
    {
        var suffix = highResolution ? "/zoom" : string.Empty;
        var primaryUrl = $"{BaseUrl}/apifront/portal/edicoes/imagem_diario/{editionId}/{pageNumber}{suffix}";
        var fallbackUrl = $"{BaseUrl}/apifront/portal/edicoes/imagem_diario/{editionId}/{pageNumber}";

        Exception? lastError = null;

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var url = (attempt == 3 && highResolution) ? fallbackUrl : primaryUrl;
            var isZoom = url.EndsWith("/zoom", StringComparison.OrdinalIgnoreCase);

            try
            {
                using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);

                // IOSE returns a 146-byte 1x1 PNG placeholder for invalid or missing pages.
                if (bytes.Length < 2048)
                    throw new InvalidDataException($"Imagem da página {pageNumber} muito pequena ({bytes.Length} bytes) — possível placeholder.");

                if (!TryReadImageDimensions(bytes, out var width, out var height))
                    throw new InvalidDataException($"Imagem da página {pageNumber} não possui cabeçalho JPEG/PNG válido.");

                if (width < 200 || height < 200)
                    throw new InvalidDataException($"Dimensões inválidas na página {pageNumber}: {width}x{height}px.");

                return new DownloadedPageImage
                {
                    PageNumber = pageNumber,
                    ImageBytes = bytes,
                    Width = width,
                    Height = height,
                    SourceUrl = url,
                    IsHighResolution = isZoom
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                if (attempt < 3)
                    await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt), ct).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException(
            $"Falha ao baixar a imagem da página {pageNumber} (edição {editionId}): {lastError?.Message}",
            lastError);
    }

    private static bool TryReadImageDimensions(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (data.Length < 24)
            return false;

        // PNG: 89 50 4E 47 0D 0A 1A 0A, IHDR width at offset 16, height at offset 20 (big-endian)
        if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
        {
            width = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
            height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
            return width > 0 && height > 0;
        }

        // JPEG: FF D8
        if (data[0] == 0xFF && data[1] == 0xD8)
        {
            int pos = 2;
            while (pos + 4 < data.Length)
            {
                if (data[pos] != 0xFF)
                {
                    pos++;
                    continue;
                }

                while (pos < data.Length && data[pos] == 0xFF)
                    pos++;

                if (pos >= data.Length)
                    break;

                byte marker = data[pos++];

                // Standalone markers without length
                if (marker == 0xD8 || marker == 0xD9 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                    continue;

                if (pos + 2 > data.Length)
                    break;

                int segmentLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
                if (segmentLength < 2 || pos + segmentLength > data.Length)
                    break;

                // SOF markers (Baseline, Extended, Progressive, etc.)
                bool isSof = (marker >= 0xC0 && marker <= 0xC3) ||
                             (marker >= 0xC5 && marker <= 0xC7) ||
                             (marker >= 0xC9 && marker <= 0xCB) ||
                             (marker >= 0xCD && marker <= 0xCF);

                if (isSof && segmentLength >= 7)
                {
                    height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos + 3, 2));
                    width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos + 5, 2));
                    return width > 0 && height > 0;
                }

                pos += segmentLength;
            }
        }

        return false;
    }

    private static int ReadInt(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Number when element.TryGetInt32(out var n) => n,
        JsonValueKind.String when int.TryParse(element.GetString(), out var n) => n,
        _ => 0
    };

    private static string ReadString(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString()?.Trim() ?? string.Empty,
        JsonValueKind.Number => element.GetRawText(),
        _ => string.Empty
    };

    private static string ReadSupplement(JsonElement suplemento, string? suplementoNome)
    {
        if (!string.IsNullOrWhiteSpace(suplementoNome))
            return suplementoNome.Trim();

        if (suplemento.ValueKind == JsonValueKind.String)
        {
            var s = suplemento.GetString()?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(s) && s != "0")
                return s;
        }
        else if (suplemento.ValueKind == JsonValueKind.Number && suplemento.TryGetInt32(out var num) && num > 0)
        {
            return "Suplemento";
        }

        return string.Empty;
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _http.Dispose();
    }
}
