using System.Diagnostics;
using System.Globalization;
using System.Text;
using FaroDiarioSE.Core.Models;

namespace FaroDiarioSE.Core.Services;

/// <summary>
/// Cross-platform OCR engine powered by Tesseract CLI (macOS, Linux, and Windows fallback).
/// Automatically caches Portuguese (por.traineddata) if not installed system-wide.
/// </summary>
public sealed class TesseractCliOcrService : IOcrService
{
    private const string PorTrainedDataUrl =
        "https://github.com/tesseract-ocr/tessdata_fast/raw/main/por.traineddata";

    private readonly string _tesseractPath;
    private readonly SemaphoreSlim _tessdataLock = new(1, 1);
    private string? _resolvedTessdataDir;

    public string EngineName => "Tesseract OCR";
    public string ActiveLanguageTag => "por";

    public TesseractCliOcrService()
    {
        _tesseractPath = FindTesseractBinary()
            ?? throw new InvalidOperationException(BuildInstallHint());
    }

    public async Task<OcrPageResult> RecognizePageAsync(
        DownloadedPageImage pageImage,
        bool enhanceForRetry = false,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var tessdataDir = await EnsurePortugueseTrainedDataAsync(ct).ConfigureAwait(false);

        var args = new List<string>
        {
            "stdin",
            "stdout",
            "-l", "por",
            "--oem", "1",
            "--psm", enhanceForRetry ? "6" : "3",
            "--dpi", enhanceForRetry ? "220" : "180"
        };

        if (enhanceForRetry)
        {
            args.Add("-c");
            args.Add("preserve_interword_spaces=1");
        }

        if (!string.IsNullOrWhiteSpace(tessdataDir))
        {
            args.Insert(2, "--tessdata-dir");
            args.Insert(3, tessdataDir);
        }

        args.Add("tsv");

        var psi = new ProcessStartInfo
        {
            FileName = _tesseractPath,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Não foi possível iniciar o processo do Tesseract OCR.");

        await using (var stdin = proc.StandardInput.BaseStream)
        {
            await stdin.WriteAsync(pageImage.ImageBytes, ct).ConfigureAwait(false);
            await stdin.FlushAsync(ct).ConfigureAwait(false);
        }

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);

        var tsv = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"Tesseract retornou erro ({proc.ExitCode}): {stderr}");

        var lines = ParseTsv(tsv);

        return new OcrPageResult
        {
            PageNumber = pageImage.PageNumber,
            ImageWidth = pageImage.Width,
            ImageHeight = pageImage.Height,
            FullText = string.Join(Environment.NewLine, lines.Select(l => l.Text)),
            Lines = lines,
            UsedEnhancedPreprocessing = enhanceForRetry
        };
    }

    private static List<OcrLineBox> ParseTsv(string tsv)
    {
        var lineMap = new Dictionary<(int Block, int Par, int Line), List<OcrWordBox>>();
        var lineOrder = new List<(int Block, int Par, int Line)>();

        using var reader = new StringReader(tsv);
        string? header = reader.ReadLine();
        if (header is null)
            return new List<OcrLineBox>();

        string? row;
        while ((row = reader.ReadLine()) is not null)
        {
            var cols = row.Split('\t');
            if (cols.Length < 12)
                continue;

            if (!int.TryParse(cols[0], out var level) || level != 5)
                continue;

            var text = cols[11].Trim();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (!int.TryParse(cols[2], out var block) ||
                !int.TryParse(cols[3], out var par) ||
                !int.TryParse(cols[4], out var lineNum))
                continue;

            if (!double.TryParse(cols[6], NumberStyles.Any, CultureInfo.InvariantCulture, out var left) ||
                !double.TryParse(cols[7], NumberStyles.Any, CultureInfo.InvariantCulture, out var top) ||
                !double.TryParse(cols[8], NumberStyles.Any, CultureInfo.InvariantCulture, out var width) ||
                !double.TryParse(cols[9], NumberStyles.Any, CultureInfo.InvariantCulture, out var height))
                continue;

            if (width <= 0 || height <= 0)
                continue;

            var key = (block, par, lineNum);
            if (!lineMap.TryGetValue(key, out var words))
            {
                words = new List<OcrWordBox>();
                lineMap[key] = words;
                lineOrder.Add(key);
            }

            words.Add(new OcrWordBox
            {
                Text = text,
                X = left,
                Y = top,
                Width = width,
                Height = height
            });
        }

        var result = new List<OcrLineBox>(lineOrder.Count);
        foreach (var key in lineOrder)
        {
            var words = lineMap[key];
            if (words.Count == 0)
                continue;

            result.Add(new OcrLineBox
            {
                Text = string.Join(" ", words.Select(w => w.Text)),
                Words = words
            });
        }

        return result;
    }

    private async Task<string?> EnsurePortugueseTrainedDataAsync(CancellationToken ct)
    {
        if (_resolvedTessdataDir is not null)
            return _resolvedTessdataDir.Length == 0 ? null : _resolvedTessdataDir;

        await _tessdataLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_resolvedTessdataDir is not null)
                return _resolvedTessdataDir.Length == 0 ? null : _resolvedTessdataDir;

            if (await SystemHasPortugueseAsync(ct).ConfigureAwait(false))
            {
                _resolvedTessdataDir = string.Empty;
                return null;
            }

            var cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FaroDiarioSE",
                "tessdata");
            Directory.CreateDirectory(cacheDir);

            var porPath = Path.Combine(cacheDir, "por.traineddata");
            if (!File.Exists(porPath) || new FileInfo(porPath).Length < 500_000)
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                var data = await http.GetByteArrayAsync(PorTrainedDataUrl, ct).ConfigureAwait(false);
                var tmp = porPath + ".tmp";
                await File.WriteAllBytesAsync(tmp, data, ct).ConfigureAwait(false);
                File.Move(tmp, porPath, overwrite: true);
            }

            _resolvedTessdataDir = cacheDir;
            return cacheDir;
        }
        finally
        {
            _tessdataLock.Release();
        }
    }

    private async Task<bool> SystemHasPortugueseAsync(CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _tesseractPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--list-langs");

            using var proc = Process.Start(psi);
            if (proc is null)
                return false;

            var output = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(l => string.Equals(l, "por", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private static string? FindTesseractBinary()
    {
        var candidates = new List<string> { "tesseract" };

        if (OperatingSystem.IsMacOS())
        {
            candidates.Add("/opt/homebrew/bin/tesseract");
            candidates.Add("/usr/local/bin/tesseract");
        }
        else if (OperatingSystem.IsLinux())
        {
            candidates.Add("/usr/bin/tesseract");
            candidates.Add("/usr/local/bin/tesseract");
        }
        else if (OperatingSystem.IsWindows())
        {
            candidates.Add(@"C:\Program Files\Tesseract-OCR\tesseract.exe");
            candidates.Add(@"C:\Program Files (x86)\Tesseract-OCR\tesseract.exe");
        }

        foreach (var candidate in candidates)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = candidate,
                    Arguments = "--version",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc is not null)
                {
                    proc.WaitForExit(3000);
                    if (proc.ExitCode == 0)
                        return candidate;
                }
            }
            catch
            {
                // try next candidate
            }
        }

        return null;
    }

    private static string BuildInstallHint()
    {
        if (OperatingSystem.IsMacOS())
            return "Tesseract OCR não encontrado. Instale via Homebrew: brew install tesseract tesseract-lang";
        if (OperatingSystem.IsLinux())
            return "Tesseract OCR não encontrado. Instale via gerenciador de pacotes: sudo apt install tesseract-ocr tesseract-ocr-por";
        return "Nenhum motor OCR disponível. No Windows, ative o pacote de idioma Português (Brasil) ou instale o Tesseract OCR.";
    }
}
