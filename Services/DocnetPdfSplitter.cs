using System.Runtime.InteropServices;
using Docnet.Core;
using Docnet.Core.Models;
using DocumentBarcodeScanner.Abstractions;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace DocumentBarcodeScanner.Services;

public sealed class DocnetPdfSplitter : IPdfSplitter
{
    /// <summary>
    /// A4 at 300 DPI (2480x3508). Render resolution matters more than we
    /// initially assumed — small barcodes like the BMI Redland delivery
    /// note sit at ~15% page width and need the extra pixels for ZXing's
    /// region detector to latch onto. The composite extractor downscales
    /// before the sweep tiers so this doesn't blow the sweep budget.
    /// </summary>
    private const int RenderWidth = 2480;
    private const int RenderHeight = 3508;

    private readonly ILogger<DocnetPdfSplitter> _logger;

    public DocnetPdfSplitter(ILogger<DocnetPdfSplitter> logger) => _logger = logger;

    public IReadOnlyList<string> SplitToPageImages(string pdfPath, string outputFolder)
    {
        List<string> output = [];
        Directory.CreateDirectory(outputFolder);

        using var docReader = DocLib.Instance.GetDocReader(
            pdfPath,
            new PageDimensions(RenderWidth, RenderHeight));

        int pageCount = docReader.GetPageCount();

        _logger.LogInformation("Rendering {File}: {Count} page(s) at up to {W}x{H}",
            Path.GetFileName(pdfPath), pageCount, RenderWidth, RenderHeight);

        for (int i = 0; i < pageCount; i++)
        {
            using var pageReader = docReader.GetPageReader(i);

            var rawBytes = pageReader.GetImage();
            int height = pageReader.GetPageHeight();
            int width = pageReader.GetPageWidth();

            if (rawBytes.Length == 0 || width <= 0 || height <= 0)
            {
                _logger.LogWarning("Skipped empty page {Page} in {File}", i + 1, pdfPath);
                continue;
            }

            var outPath = Path.Combine(outputFolder,
                $"{Path.GetFileNameWithoutExtension(pdfPath)}_page_{i + 1}.png");

            EncodeToPng(rawBytes, width, height, outPath);

            output.Add(outPath);

            _logger.LogInformation(
                "Rendered page {Page} ({W}x{H}, {Pixels:N0} px) to {Path}",
                i + 1, width, height,
                (long)width * height,
                Path.GetFileName(outPath));
        }

        return output;
    }

    private static void EncodeToPng(byte[] rawBgra, int width, int height, string outPath)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

        using var bitmap = new SKBitmap(info);
        Marshal.Copy(rawBgra, 0, bitmap.GetPixels(), rawBgra.Length);

        using var image = SKImageFromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, quality: 90);

        using var fileStream = File.Create(outPath);
        encoded.SaveTo(fileStream);
    }

    private static SKImage SKImageFromBitmap(SKBitmap bitmap)
        => SKImage.FromBitmap(bitmap);
}