using System.Collections.Concurrent;
using FaroDiarioSE.Core.Models;

namespace FaroDiarioSE.Core.Services;

public sealed class DiarioPipelineService
{
    private readonly IoseApiClient _apiClient;
    private readonly IOcrService _ocrService;
    private readonly SearchablePdfGenerator _pdfGenerator;
    private readonly PdfReviewerService _reviewer;

    public DiarioPipelineService(
        IoseApiClient apiClient,
        IOcrService ocrService,
        SearchablePdfGenerator pdfGenerator,
        PdfReviewerService reviewer)
    {
        _apiClient = apiClient;
        _ocrService = ocrService;
        _pdfGenerator = pdfGenerator;
        _reviewer = reviewer;
    }

    public async Task<PipelineResult> GenerateAndReviewEditionAsync(
        EditionInfo edition,
        string outputPdfPath,
        PipelineOptions? options = null,
        IProgress<PipelineProgress>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new PipelineOptions();
        int maxAttempts = Math.Max(1, options.MaxReviewAttempts);

        Report(progress, PipelineStage.FetchingMetadata, 1, maxAttempts, 0, 1, 2,
            $"Consultando lista de páginas da edição {edition.Number} (ID {edition.Id})...");

        var pageLinks = await _apiClient.GetEditionPagesAsync(edition.Id, ct).ConfigureAwait(false);
        int expectedPages = pageLinks.Count > 0 ? pageLinks.Count : edition.PageCount;

        if (expectedPages <= 0)
        {
            return new PipelineResult
            {
                Success = false,
                OutputPdfPath = outputPdfPath,
                Edition = edition,
                TotalAttempts = 0,
                SummaryMessage = $"Não foi possível determinar a quantidade de páginas da edição {edition.Id}."
            };
        }

        var pageNumbers = pageLinks.Count > 0
            ? pageLinks.Select(p => p.PageNumber).OrderBy(p => p).ToList()
            : Enumerable.Range(1, expectedPages).ToList();

        var downloadedImages = new ConcurrentDictionary<int, DownloadedPageImage>();
        var ocrResults = new ConcurrentDictionary<int, OcrPageResult>();
        var reviewHistory = new List<PdfReviewReport>();

        await DownloadPagesAsync(
            edition.Id,
            pageNumbers,
            options.UseHighResolution,
            options.MaxDownloadConcurrency,
            downloadedImages,
            attempt: 1,
            maxAttempts: maxAttempts,
            progress: progress,
            ct: ct).ConfigureAwait(false);

        await RunOcrOnPagesAsync(
            pageNumbers,
            downloadedImages,
            ocrResults,
            enhanceForRetry: false,
            attempt: 1,
            maxAttempts: maxAttempts,
            progress: progress,
            ct: ct).ConfigureAwait(false);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            Report(progress, PipelineStage.GeneratingPdf, attempt, maxAttempts, attempt, maxAttempts, 82,
                $"[Tentativa {attempt}/{maxAttempts}] Gerando PDF pesquisável ({expectedPages} páginas)...");

            var orderedImages = pageNumbers
                .Where(downloadedImages.ContainsKey)
                .Select(p => downloadedImages[p])
                .ToList();

            var orderedOcr = pageNumbers
                .Where(ocrResults.ContainsKey)
                .Select(p => ocrResults[p])
                .ToList();

            await Task.Run(() =>
                _pdfGenerator.GeneratePdf(edition, orderedImages, orderedOcr, outputPdfPath, ct), ct)
                .ConfigureAwait(false);

            Report(progress, PipelineStage.ReviewingPdf, attempt, maxAttempts, attempt, maxAttempts, 92,
                $"[Tentativa {attempt}/{maxAttempts}] Revisando PDF gerado (integridade, páginas, imagens e texto pesquisável)...");

            var review = await Task.Run(() =>
                _reviewer.ReviewPdf(outputPdfPath, attempt, expectedPages, orderedImages, orderedOcr), ct)
                .ConfigureAwait(false);

            reviewHistory.Add(review);

            if (review.IsApproved)
            {
                int totalWords = review.PageMetrics.Sum(m => m.ExtractedPdfWordCount);
                var successMsg = $"PDF aprovado na revisão (tentativa {attempt}/{maxAttempts}) sem erros! " +
                                 $"{review.ActualPageCount} páginas, {totalWords:N0} palavras pesquisáveis, " +
                                 $"{review.FileSizeBytes / (1024.0 * 1024.0):F2} MB.";

                Report(progress, PipelineStage.Completed, attempt, maxAttempts, expectedPages, expectedPages, 100, successMsg);

                return new PipelineResult
                {
                    Success = true,
                    OutputPdfPath = outputPdfPath,
                    Edition = edition,
                    TotalAttempts = attempt,
                    ReviewHistory = reviewHistory,
                    SummaryMessage = successMsg
                };
            }

            var errorSummary = string.Join(" | ", review.Errors.Take(3).Select(e => e.Message));
            if (attempt >= maxAttempts)
            {
                var failMsg = $"Revisão ainda encontrou {review.Errors.Count} erro(s) após {maxAttempts} tentativas: {errorSummary}";
                Report(progress, PipelineStage.Failed, attempt, maxAttempts, attempt, maxAttempts, 100, failMsg);

                return new PipelineResult
                {
                    Success = false,
                    OutputPdfPath = outputPdfPath,
                    Edition = edition,
                    TotalAttempts = attempt,
                    ReviewHistory = reviewHistory,
                    SummaryMessage = failMsg
                };
            }

            Report(progress, PipelineStage.RetryingFailedPages, attempt, maxAttempts, attempt, maxAttempts, 65,
                $"[Tentativa {attempt}/{maxAttempts}] Revisão encontrou {review.Errors.Count} erro(s): {errorSummary}. Refazendo...");

            var toRedownload = review.PagesNeedingRedownload;
            var toReOcr = review.PagesNeedingReOcr;

            foreach (var p in pageNumbers)
            {
                if (!downloadedImages.ContainsKey(p))
                    toRedownload.Add(p);
                if (!ocrResults.ContainsKey(p))
                    toReOcr.Add(p);
            }

            if (toRedownload.Count > 0)
            {
                bool useHiRes = attempt < 3 ? options.UseHighResolution : false;
                await DownloadPagesAsync(
                    edition.Id,
                    toRedownload.OrderBy(p => p).ToList(),
                    useHiRes,
                    Math.Min(2, options.MaxDownloadConcurrency),
                    downloadedImages,
                    attempt: attempt + 1,
                    maxAttempts: maxAttempts,
                    progress: progress,
                    ct: ct).ConfigureAwait(false);

                foreach (var p in toRedownload)
                    toReOcr.Add(p);
            }

            if (toReOcr.Count > 0)
            {
                await RunOcrOnPagesAsync(
                    toReOcr.OrderBy(p => p).ToList(),
                    downloadedImages,
                    ocrResults,
                    enhanceForRetry: true,
                    attempt: attempt + 1,
                    maxAttempts: maxAttempts,
                    progress: progress,
                    ct: ct).ConfigureAwait(false);
            }
        }

        return new PipelineResult
        {
            Success = false,
            OutputPdfPath = outputPdfPath,
            Edition = edition,
            TotalAttempts = maxAttempts,
            ReviewHistory = reviewHistory,
            SummaryMessage = "O processo terminou sem aprovação na revisão."
        };
    }

    private async Task DownloadPagesAsync(
        int editionId,
        IReadOnlyList<int> pagesToDownload,
        bool highResolution,
        int maxConcurrency,
        ConcurrentDictionary<int, DownloadedPageImage> target,
        int attempt,
        int maxAttempts,
        IProgress<PipelineProgress>? progress,
        CancellationToken ct)
    {
        int completed = 0;
        int total = pagesToDownload.Count;
        using var semaphore = new SemaphoreSlim(Math.Max(1, maxConcurrency));

        var tasks = pagesToDownload.Select(async pageNum =>
        {
            await semaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var img = await _apiClient.DownloadPageImageAsync(editionId, pageNum, highResolution, ct).ConfigureAwait(false);
                target[pageNum] = img;

                int done = Interlocked.Increment(ref completed);
                double pct = 5.0 + (35.0 * done / Math.Max(1, total));
                Report(progress, PipelineStage.DownloadingImages, attempt, maxAttempts, done, total, pct,
                    $"Baixando imagem da página {pageNum} ({done}/{total}) — {img.Width}×{img.Height}px...");
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task RunOcrOnPagesAsync(
        IReadOnlyList<int> pagesToOcr,
        ConcurrentDictionary<int, DownloadedPageImage> images,
        ConcurrentDictionary<int, OcrPageResult> target,
        bool enhanceForRetry,
        int attempt,
        int maxAttempts,
        IProgress<PipelineProgress>? progress,
        CancellationToken ct)
    {
        int done = 0;
        int total = pagesToOcr.Count;

        foreach (var pageNum in pagesToOcr)
        {
            ct.ThrowIfCancellationRequested();
            if (!images.TryGetValue(pageNum, out var img))
                continue;

            var ocr = await _ocrService.RecognizePageAsync(img, enhanceForRetry, ct).ConfigureAwait(false);
            target[pageNum] = ocr;

            done++;
            double pct = 40.0 + (40.0 * done / Math.Max(1, total));
            var modeTag = enhanceForRetry ? " [modo contraste aprimorado]" : string.Empty;
            Report(progress, PipelineStage.RunningOcr, attempt, maxAttempts, done, total, pct,
                $"OCR ({_ocrService.EngineName} / {_ocrService.ActiveLanguageTag}) página {pageNum} ({done}/{total}) — {ocr.WordCount} palavras{modeTag}");
        }
    }

    private static void Report(
        IProgress<PipelineProgress>? progress,
        PipelineStage stage,
        int attempt,
        int maxAttempts,
        int current,
        int total,
        double percent,
        string message)
    {
        progress?.Report(new PipelineProgress
        {
            Stage = stage,
            AttemptNumber = attempt,
            MaxAttempts = maxAttempts,
            CurrentStep = current,
            TotalSteps = total,
            OverallPercent = percent,
            Message = message
        });
    }
}
