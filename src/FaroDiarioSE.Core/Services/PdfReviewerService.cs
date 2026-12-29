using System.Globalization;
using System.Text;
using FaroDiarioSE.Core.Models;
using UglyToad.PdfPig;

namespace FaroDiarioSE.Core.Services;

public sealed class PdfReviewerService
{
    public PdfReviewReport ReviewPdf(
        string pdfPath,
        int attemptNumber,
        int expectedPageCount,
        IReadOnlyList<DownloadedPageImage> sourceImages,
        IReadOnlyList<OcrPageResult> ocrResults)
    {
        if (!File.Exists(pdfPath))
        {
            var missingReport = new PdfReviewReport
            {
                AttemptNumber = attemptNumber,
                PdfPath = pdfPath,
                ExpectedPageCount = expectedPageCount
            };
            missingReport.Errors.Add(new PdfReviewError
            {
                ErrorType = ReviewErrorType.FileMissingOrEmpty,
                Message = "O arquivo PDF gerado não foi encontrado no disco."
            });
            return missingReport;
        }

        var fileInfo = new FileInfo(pdfPath);
        if (fileInfo.Length < 4096)
        {
            var smallReport = new PdfReviewReport
            {
                AttemptNumber = attemptNumber,
                PdfPath = pdfPath,
                FileSizeBytes = fileInfo.Length,
                ExpectedPageCount = expectedPageCount
            };
            smallReport.Errors.Add(new PdfReviewError
            {
                ErrorType = ReviewErrorType.FileMissingOrEmpty,
                Message = $"O arquivo PDF está muito pequeno ({fileInfo.Length} bytes) e provavelmente está vazio ou corrompido."
            });
            return smallReport;
        }

        var imageByPage = sourceImages.ToDictionary(i => i.PageNumber);
        var ocrByPage = ocrResults.ToDictionary(o => o.PageNumber);

        try
        {
            using var document = PdfDocument.Open(pdfPath);
            int actualPages = document.NumberOfPages;

            var report = new PdfReviewReport
            {
                AttemptNumber = attemptNumber,
                PdfPath = pdfPath,
                FileSizeBytes = fileInfo.Length,
                ExpectedPageCount = expectedPageCount,
                ActualPageCount = actualPages
            };

            if (actualPages != expectedPageCount)
            {
                report.Errors.Add(new PdfReviewError
                {
                    ErrorType = ReviewErrorType.PageCountMismatch,
                    Message = $"Divergência na quantidade de páginas: esperado {expectedPageCount}, encontrado {actualPages}."
                });
            }

            int pagesToCheck = Math.Min(actualPages, expectedPageCount);
            for (int pageNum = 1; pageNum <= pagesToCheck; pageNum++)
            {
                var page = document.GetPage(pageNum);
                bool pagePassed = true;

                imageByPage.TryGetValue(pageNum, out var srcImg);
                ocrByPage.TryGetValue(pageNum, out var ocrPage);

                if (page.Width < 100 || page.Height < 100)
                {
                    pagePassed = false;
                    report.Errors.Add(new PdfReviewError
                    {
                        PageNumber = pageNum,
                        ErrorType = ReviewErrorType.PageDimensionsInvalid,
                        Message = $"Página {pageNum}: dimensões inválidas ({page.Width:F0}x{page.Height:F0} pt).",
                        RequiresRedownload = true
                    });
                }

                var pdfImages = page.GetImages().ToList();
                var hasValidImage = pdfImages.Any(pi => pi.WidthInSamples >= 200 && pi.HeightInSamples >= 200);
                if (!hasValidImage)
                {
                    pagePassed = false;
                    report.Errors.Add(new PdfReviewError
                    {
                        PageNumber = pageNum,
                        ErrorType = ReviewErrorType.MissingOrInvalidImage,
                        Message = $"Página {pageNum}: imagem ausente ou corrompida no PDF (encontradas: {pdfImages.Count}).",
                        RequiresRedownload = true,
                        RequiresReOcr = true
                    });
                }

                var extractedText = page.Text ?? string.Empty;
                var extractedWords = page.GetWords().Select(w => w.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();

                int ocrWordCount = ocrPage?.WordCount ?? 0;
                double matchRatio = 1.0;

                if (ocrWordCount == 0)
                {
                    pagePassed = false;
                    report.Errors.Add(new PdfReviewError
                    {
                        PageNumber = pageNum,
                        ErrorType = ReviewErrorType.MissingSearchableText,
                        Message = $"Página {pageNum}: OCR não extraiu nenhum texto pesquisável.",
                        RequiresReOcr = true
                    });
                    matchRatio = 0.0;
                }
                else if (extractedWords.Count == 0 || string.IsNullOrWhiteSpace(extractedText))
                {
                    pagePassed = false;
                    report.Errors.Add(new PdfReviewError
                    {
                        PageNumber = pageNum,
                        ErrorType = ReviewErrorType.MissingSearchableText,
                        Message = $"Página {pageNum}: camada de texto pesquisável ausente no PDF gerado (OCR tinha {ocrWordCount} palavras).",
                        RequiresReOcr = true
                    });
                    matchRatio = 0.0;
                }
                else
                {
                    int replacementCount = extractedText.Count(c => c == '\uFFFD');
                    if (replacementCount > Math.Max(3, extractedText.Length * 0.05))
                    {
                        pagePassed = false;
                        report.Errors.Add(new PdfReviewError
                        {
                            PageNumber = pageNum,
                            ErrorType = ReviewErrorType.TextEncodingGarbled,
                            Message = $"Página {pageNum}: detectados {replacementCount} caracteres corrompidos na camada de texto.",
                            RequiresReOcr = true
                        });
                    }

                    var normalizedPdfText = NormalizeForSearch(extractedText);
                    var sampleTokens = ocrPage!.Lines
                        .SelectMany(l => l.Words)
                        .Select(w => NormalizeForSearch(w.Text))
                        .Where(t => t.Length >= 3)
                        .Distinct()
                        .ToList();

                    if (sampleTokens.Count > 0)
                    {
                        int found = sampleTokens.Count(tok => normalizedPdfText.Contains(tok, StringComparison.Ordinal));
                        matchRatio = (double)found / sampleTokens.Count;

                        if (matchRatio < 0.75)
                        {
                            pagePassed = false;
                            report.Errors.Add(new PdfReviewError
                            {
                                PageNumber = pageNum,
                                ErrorType = ReviewErrorType.LowTextCoverage,
                                Message = $"Página {pageNum}: cobertura de texto pesquisável baixa ({matchRatio:P0} das palavras do OCR encontradas no PDF).",
                                RequiresReOcr = true
                            });
                        }
                    }
                }

                report.PageMetrics.Add(new PageReviewMetrics
                {
                    PageNumber = pageNum,
                    ExpectedImageWidth = srcImg?.Width ?? 0,
                    ExpectedImageHeight = srcImg?.Height ?? 0,
                    EmbeddedImageCount = pdfImages.Count,
                    OcrWordCount = ocrWordCount,
                    ExtractedPdfWordCount = extractedWords.Count,
                    WordMatchRatio = matchRatio,
                    Passed = pagePassed
                });
            }

            return report;
        }
        catch (Exception ex)
        {
            var errReport = new PdfReviewReport
            {
                AttemptNumber = attemptNumber,
                PdfPath = pdfPath,
                FileSizeBytes = fileInfo.Length,
                ExpectedPageCount = expectedPageCount
            };
            errReport.Errors.Add(new PdfReviewError
            {
                ErrorType = ReviewErrorType.PdfCorrupted,
                Message = $"Erro ao abrir/validar o PDF gerado: {ex.Message}"
            });
            return errReport;
        }
    }

    private static string NormalizeForSearch(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
