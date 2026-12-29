namespace FaroDiarioSE.Core.Models;

public sealed class DownloadedPageImage
{
    public int PageNumber { get; init; }
    public byte[] ImageBytes { get; init; } = Array.Empty<byte>();
    public int Width { get; init; }
    public int Height { get; init; }
    public string SourceUrl { get; init; } = string.Empty;
    public bool IsHighResolution { get; init; }
}

public sealed class OcrWordBox
{
    public string Text { get; init; } = string.Empty;
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
}

public sealed class OcrLineBox
{
    public string Text { get; init; } = string.Empty;
    public List<OcrWordBox> Words { get; init; } = new();
}

public sealed class OcrPageResult
{
    public int PageNumber { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    public string FullText { get; init; } = string.Empty;
    public List<OcrLineBox> Lines { get; init; } = new();
    public int WordCount => Lines.Sum(l => l.Words.Count);
    public bool UsedEnhancedPreprocessing { get; init; }
}

public enum ReviewErrorType
{
    FileMissingOrEmpty,
    PdfCorrupted,
    PageCountMismatch,
    PageDimensionsInvalid,
    MissingOrInvalidImage,
    MissingSearchableText,
    LowTextCoverage,
    TextEncodingGarbled
}

public sealed class PdfReviewError
{
    public int? PageNumber { get; init; }
    public ReviewErrorType ErrorType { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool RequiresRedownload { get; init; }
    public bool RequiresReOcr { get; init; }
}

public sealed class PageReviewMetrics
{
    public int PageNumber { get; init; }
    public int ExpectedImageWidth { get; init; }
    public int ExpectedImageHeight { get; init; }
    public int EmbeddedImageCount { get; init; }
    public int OcrWordCount { get; init; }
    public int ExtractedPdfWordCount { get; init; }
    public double WordMatchRatio { get; init; }
    public bool Passed { get; init; }
}

public sealed class PdfReviewReport
{
    public int AttemptNumber { get; init; }
    public string PdfPath { get; init; } = string.Empty;
    public long FileSizeBytes { get; init; }
    public int ExpectedPageCount { get; init; }
    public int ActualPageCount { get; init; }
    public List<PdfReviewError> Errors { get; init; } = new();
    public List<PageReviewMetrics> PageMetrics { get; init; } = new();

    public bool IsApproved => Errors.Count == 0;

    public HashSet<int> PagesNeedingRedownload =>
        Errors.Where(e => e.RequiresRedownload && e.PageNumber.HasValue)
              .Select(e => e.PageNumber!.Value)
              .ToHashSet();

    public HashSet<int> PagesNeedingReOcr =>
        Errors.Where(e => e.RequiresReOcr && e.PageNumber.HasValue)
              .Select(e => e.PageNumber!.Value)
              .ToHashSet();
}

public enum PipelineStage
{
    FetchingMetadata,
    DownloadingImages,
    RunningOcr,
    GeneratingPdf,
    ReviewingPdf,
    RetryingFailedPages,
    Completed,
    Failed
}

public sealed class PipelineProgress
{
    public PipelineStage Stage { get; init; }
    public int AttemptNumber { get; init; }
    public int MaxAttempts { get; init; }
    public int CurrentStep { get; init; }
    public int TotalSteps { get; init; }
    public double OverallPercent { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class PipelineOptions
{
    public bool UseHighResolution { get; init; } = true;
    public int MaxReviewAttempts { get; init; } = 5;
    public int MaxDownloadConcurrency { get; init; } = 4;
}

public sealed class PipelineResult
{
    public bool Success { get; init; }
    public string OutputPdfPath { get; init; } = string.Empty;
    public EditionInfo Edition { get; init; } = new();
    public int TotalAttempts { get; init; }
    public List<PdfReviewReport> ReviewHistory { get; init; } = new();
    public PdfReviewReport? FinalReview => ReviewHistory.LastOrDefault();
    public string SummaryMessage { get; init; } = string.Empty;
}
