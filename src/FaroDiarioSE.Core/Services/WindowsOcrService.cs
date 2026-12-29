#if WINDOWS_OCR
using System.Runtime.InteropServices.WindowsRuntime;
using FaroDiarioSE.Core.Models;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace FaroDiarioSE.Core.Services;

public sealed class WindowsOcrService : IOcrService
{
    private readonly OcrEngine _engine;

    public string EngineName => "Windows Native OCR";
    public string ActiveLanguageTag { get; }

    public WindowsOcrService()
    {
        OcrEngine? engine = null;
        string? langTag = null;

        var preferred = new Language("pt-BR");
        if (OcrEngine.IsLanguageSupported(preferred))
        {
            engine = OcrEngine.TryCreateFromLanguage(preferred);
            langTag = preferred.LanguageTag;
        }

        if (engine is null)
        {
            var anyPortuguese = OcrEngine.AvailableRecognizerLanguages
                .FirstOrDefault(l => l.LanguageTag.StartsWith("pt", StringComparison.OrdinalIgnoreCase));
            if (anyPortuguese is not null)
            {
                engine = OcrEngine.TryCreateFromLanguage(anyPortuguese);
                langTag = anyPortuguese.LanguageTag;
            }
        }

        if (engine is null)
        {
            engine = OcrEngine.TryCreateFromUserProfileLanguages();
            langTag = engine?.RecognizerLanguage.LanguageTag;
        }

        if (engine is null)
        {
            var first = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault();
            if (first is not null)
            {
                engine = OcrEngine.TryCreateFromLanguage(first);
                langTag = first.LanguageTag;
            }
        }

        _engine = engine ?? throw new InvalidOperationException(
            "Nenhum pacote de idioma OCR do Windows foi encontrado.");
        ActiveLanguageTag = langTag ?? _engine.RecognizerLanguage.LanguageTag;
    }

    public async Task<OcrPageResult> RecognizePageAsync(
        DownloadedPageImage pageImage,
        bool enhanceForRetry = false,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        using var ras = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(pageImage.ImageBytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        ras.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(ras);

        uint origW = decoder.PixelWidth;
        uint origH = decoder.PixelHeight;
        uint maxDim = OcrEngine.MaxImageDimension;

        double scale = 1.0;
        if (origW > maxDim || origH > maxDim)
            scale = Math.Min((double)maxDim / origW, (double)maxDim / origH);
        else if (enhanceForRetry && Math.Max(origW, origH) < 2200)
            scale = Math.Min(1.35, Math.Min((double)maxDim / origW, (double)maxDim / origH));

        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(1, Math.Round(origW * scale)),
            ScaledHeight = (uint)Math.Max(1, Math.Round(origH * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant
        };

        using var rawBitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage);

        using var processedBitmap = enhanceForRetry
            ? EnhanceContrastGrayscale(rawBitmap)
            : rawBitmap;

        ct.ThrowIfCancellationRequested();
        var ocrResult = await _engine.RecognizeAsync(processedBitmap);

        double invScaleX = (double)origW / processedBitmap.PixelWidth;
        double invScaleY = (double)origH / processedBitmap.PixelHeight;

        var lines = new List<OcrLineBox>(ocrResult.Lines.Count);
        foreach (var line in ocrResult.Lines)
        {
            var words = new List<OcrWordBox>(line.Words.Count);
            foreach (var word in line.Words)
            {
                if (string.IsNullOrWhiteSpace(word.Text))
                    continue;

                words.Add(new OcrWordBox
                {
                    Text = word.Text,
                    X = word.BoundingRect.X * invScaleX,
                    Y = word.BoundingRect.Y * invScaleY,
                    Width = word.BoundingRect.Width * invScaleX,
                    Height = word.BoundingRect.Height * invScaleY
                });
            }

            if (words.Count > 0)
                lines.Add(new OcrLineBox { Text = line.Text, Words = words });
        }

        return new OcrPageResult
        {
            PageNumber = pageImage.PageNumber,
            ImageWidth = (int)origW,
            ImageHeight = (int)origH,
            FullText = string.Join(Environment.NewLine, lines.Select(l => l.Text)),
            Lines = lines,
            UsedEnhancedPreprocessing = enhanceForRetry
        };
    }

    private static SoftwareBitmap EnhanceContrastGrayscale(SoftwareBitmap source)
    {
        int width = source.PixelWidth;
        int height = source.PixelHeight;
        var pixels = new byte[width * height * 4];
        source.CopyToBuffer(pixels.AsBuffer());

        const double contrast = 1.45;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            double b = pixels[i];
            double g = pixels[i + 1];
            double r = pixels[i + 2];
            double gray = 0.299 * r + 0.587 * g + 0.114 * b;
            double adjusted = (gray - 128.0) * contrast + 128.0;
            byte val = (byte)Math.Clamp((int)Math.Round(adjusted), 0, 255);

            pixels[i] = val;
            pixels[i + 1] = val;
            pixels[i + 2] = val;
            pixels[i + 3] = 255;
        }

        var output = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        output.CopyFromBuffer(pixels.AsBuffer());
        return output;
    }
}
#endif
