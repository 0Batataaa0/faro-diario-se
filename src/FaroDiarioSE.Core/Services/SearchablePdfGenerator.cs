using FaroDiarioSE.Core.Models;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace FaroDiarioSE.Core.Services;

public sealed class SearchablePdfGenerator
{
    private const double TargetPageWidthPoints = 595.28;

    public void GeneratePdf(
        EditionInfo edition,
        IReadOnlyList<DownloadedPageImage> images,
        IReadOnlyList<OcrPageResult> ocrResults,
        string outputPdfPath,
        CancellationToken ct = default)
    {
        CrossPlatformFontResolver.EnsureInitialized();

        if (images.Count == 0)
            throw new InvalidOperationException("Nenhuma imagem disponível para gerar o PDF.");

        var ocrByPage = ocrResults.ToDictionary(r => r.PageNumber);
        var orderedImages = images.OrderBy(i => i.PageNumber).ToList();

        var directory = Path.GetDirectoryName(outputPdfPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = outputPdfPath + ".tmp";

        using (var document = new PdfDocument())
        {
            document.Info.Title = edition.DisplayTitle;
            document.Info.Author = "Imprensa Oficial de Sergipe (IOSE)";
            document.Info.Subject = $"Diário Oficial de Sergipe - {edition.DateFormatted} (Edição {edition.Number})";
            document.Info.Creator = "Faro Diário SE - Gerador de PDF Pesquisável";
            document.Info.Keywords = $"Diário Oficial, Sergipe, IOSE, {edition.DateFormatted}, Edição {edition.Number}";

            var transparentBrush = new XSolidBrush(XColor.FromArgb(0, 0, 0, 0));

            foreach (var img in orderedImages)
            {
                ct.ThrowIfCancellationRequested();

                double pageWidth = TargetPageWidthPoints;
                double pageHeight = pageWidth * ((double)img.Height / Math.Max(1, img.Width));

                var page = document.AddPage();
                page.Width = XUnit.FromPoint(pageWidth);
                page.Height = XUnit.FromPoint(pageHeight);

                using var gfx = XGraphics.FromPdfPage(page);

                // 1. Preserve the original Diário Oficial page image 100% intact
                using (var imgStream = new MemoryStream(img.ImageBytes, 0, img.ImageBytes.Length, writable: false, publiclyVisible: true))
                using (var xImg = XImage.FromStream(imgStream))
                {
                    gfx.DrawImage(xImg, 0, 0, pageWidth, pageHeight);
                }

                // 2. Overlay invisible searchable text aligned to each OCR word's exact position
                if (ocrByPage.TryGetValue(img.PageNumber, out var ocrPage) && ocrPage.Lines.Count > 0)
                {
                    double scaleX = pageWidth / Math.Max(1, ocrPage.ImageWidth);
                    double scaleY = pageHeight / Math.Max(1, ocrPage.ImageHeight);

                    foreach (var line in ocrPage.Lines)
                    {
                        foreach (var word in line.Words)
                        {
                            if (string.IsNullOrWhiteSpace(word.Text))
                                continue;

                            double wordX = word.X * scaleX;
                            double wordY = word.Y * scaleY;
                            double wordW = Math.Max(1.0, word.Width * scaleX);
                            double wordH = Math.Max(4.0, word.Height * scaleY);

                            double fontSize = Math.Clamp(wordH * 0.85, 4.0, 48.0);
                            var font = new XFont(CrossPlatformFontResolver.DefaultFontFamily, fontSize, XFontStyleEx.Regular);

                            var textToDraw = word.Text + " ";
                            var measured = gfx.MeasureString(word.Text, font);

                            double horizScale = measured.Width > 0.5
                                ? Math.Clamp(wordW / measured.Width, 0.35, 2.5)
                                : 1.0;

                            var state = gfx.Save();
                            try
                            {
                                double baselineY = wordY + wordH * 0.82;
                                gfx.TranslateTransform(wordX, baselineY);
                                if (Math.Abs(horizScale - 1.0) > 0.03)
                                    gfx.ScaleTransform(horizScale, 1.0);

                                gfx.DrawString(textToDraw, font, transparentBrush, 0, 0, XStringFormats.BaseLineLeft);
                            }
                            finally
                            {
                                gfx.Restore(state);
                            }
                        }
                    }
                }
            }

            document.Save(tempPath);
        }

        File.Move(tempPath, outputPdfPath, overwrite: true);
    }
}
