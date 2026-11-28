using DocumentBarcodeScanner.Abstractions;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using RapidOcrNet;
using SkiaSharp;

using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace DocumentBarcodeScanner.Services;

/// <summary>
/// Last-chance recovery: when ZXing/ZXingCpp can't decode the barcode pattern,
/// OCR the human-readable digits printed under or beside it.
/// Uses RapidOcrNet's bundled PP-OCR models (no external model files needed).
/// </summary>
public sealed class OcrBarcodeFallback : IDisposable
{
    private readonly RapidOcr? _ocr;
    private readonly ILogger<OcrBarcodeFallback> _logger;
    private readonly IBarcodeRegionDetector _regionDetector;

    public bool IsAvailable => _ocr is not null;

    public OcrBarcodeFallback(
        string _modelFolder,
        IBarcodeRegionDetector regionDetector,
        ILogger<OcrBarcodeFallback> logger)
    {
        _logger = logger;
        _regionDetector = regionDetector;

        try
        {
            _ocr = new RapidOcr();
            _ocr.InitModels();
            _logger.LogInformation("OCR fallback initialised with built-in models");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialise RapidOCR");
        }
    }

    public string? TryRecoverBarcode(Mat gray)
    {
        if (_ocr is null || gray.Empty())
            return null;

        try
        {
            var regions = _regionDetector.IsAvailable
                ? _regionDetector.DetectRegions(gray)
                : [];

            if (regions.Count == 0)
                regions = [new Rect(0, 0, gray.Width, gray.Height)];

            foreach (var region in regions)
            {
                var recovered = TryOcrRegion(gray, region);
                if (recovered is not null)
                    return recovered;
            }

            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OCR fallback failed.");
            return null;
        }
    }

    private string? TryOcrRegion(Mat gray, Rect region)
    {
        try
        {
            using var roi = gray[region].Clone();

            if (roi.Height < 20 || roi.Width < 40)
                return null;

            if (roi.Height < 60)
            {
                double scale = 60.0 / roi.Height;
                var size = new Size((int)(roi.Width * scale), (int)(roi.Height * scale));
                Cv2.Resize(roi, roi, size, interpolation: InterpolationFlags.Cubic);
            }

            Cv2.ImEncode(".png", roi, out var bytes);
            using var skBitmap = SKBitmap.Decode(bytes);

            var result = _ocr!.Detect(skBitmap, RapidOcrOptions.Default);

            var blocks = result?.TextBlocks;
            if (blocks is null)
                return null;

            var text = string.Join(" ", blocks
                .Select(b => b.Text ?? string.Empty)
                .Where(t => !string.IsNullOrWhiteSpace(t)));

            if (string.IsNullOrWhiteSpace(text))
                return null;

            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("OCR raw text: {Text}", text);

            var match = System.Text.RegularExpressions.Regex.Match(
                text, @"\b(\d{8,14})\b");

            if (!match.Success)
                return null;

            var candidate = match.Groups[1].Value;

            if (!BarcodeValidation.IsValidUnknownFormat(candidate))
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                    _logger.LogDebug("OCR candidate {Candidate} failed checksum", candidate);
                return null;
            }

            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation("OCR recovered barcode: {Barcode}", candidate);

            return candidate;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OCR region failed.");
            return null;
        }
    }

    public void Dispose() => _ocr?.Dispose();
}