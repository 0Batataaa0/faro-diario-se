using FaroDiarioSE.Core.Models;

namespace FaroDiarioSE.Core.Services;

public interface IOcrService
{
    string EngineName { get; }
    string ActiveLanguageTag { get; }

    Task<OcrPageResult> RecognizePageAsync(
        DownloadedPageImage pageImage,
        bool enhanceForRetry = false,
        CancellationToken ct = default);
}

public static class OcrServiceFactory
{
    public static IOcrService CreateBestAvailable()
    {
#if WINDOWS_OCR
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            try
            {
                return new WindowsOcrService();
            }
            catch
            {
                // Fallback to Tesseract CLI if Windows OCR language pack is unavailable
            }
        }
#endif
        return new TesseractCliOcrService();
    }
}
