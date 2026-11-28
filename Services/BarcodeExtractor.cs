using DocumentBarcodeScanner.Abstractions;
using DocumentBarcodeScanner.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenCvSharp;
using ZXing;
using ZXing.Common;
using ZXing.OpenCV;

using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace DocumentBarcodeScanner.Services;

/// <summary>
/// Pure ZXing.Net decoder. No AI, no OCR, no region detection.
/// </summary>
public sealed class BarcodeExtractor : IBarcodeExtractor
{
    private readonly BarcodeReader _reader;
    private readonly ILogger<BarcodeExtractor> _logger;

    public BarcodeExtractor(
        IOptions<ScannerOptions> options,
        ILogger<BarcodeExtractor> logger)
    {
        _logger = logger;
        var allowedFormats = ParseAllowedFormats(options.Value.AllowedBarcodeFormats);

        if (allowedFormats.Count == 0)
        {
            allowedFormats =
            [
                BarcodeFormat.UPC_A, BarcodeFormat.EAN_13,
                BarcodeFormat.CODE_128, BarcodeFormat.CODE_39,
                BarcodeFormat.ITF
            ];
            _logger.LogWarning("No valid AllowedBarcodeFormats; using defaults.");
        }
        else if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("ZXing.Net direct decoder configured: {Formats}",
                string.Join(",", allowedFormats));
        }

        _reader = new BarcodeReader
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats = allowedFormats
            }
        };
    }

    public BarcodeScanResult Extract(Stream imageStream)
    {
        using var ms = new MemoryStream();
        imageStream.CopyTo(ms);
        using var original = Cv2.ImDecode(ms.ToArray(), ImreadModes.Color);
        if (original.Empty())
            return BarcodeScanResult.Empty(ScanStage.Direct);

        using var gray = ToGray(original);
        if (gray.Empty())
            return BarcodeScanResult.Empty(ScanStage.Direct);

        var direct = SafeDecode(original);
        if (direct.Count > 0) return new(direct, ScanStage.Direct);

        var grayHits = SafeDecode(gray);
        if (grayHits.Count > 0) return new(grayHits, ScanStage.Direct);

        using (var inverted = new Mat())
        {
            Cv2.BitwiseNot(gray, inverted);
            var invHits = SafeDecode(inverted);
            if (invHits.Count > 0) return new(invHits, ScanStage.Direct);
        }

        var fullHits = TryVariants(gray);
        if (fullHits.Count > 0) return new(fullHits, ScanStage.Enhanced);

        return BarcodeScanResult.Empty(ScanStage.Direct);
    }

    /// <summary>Exposed for the composite to decode sub-regions.</summary>
    public IReadOnlyList<string> DecodeRegion(Mat gray)
    {
        if (gray.Empty()) return [];

        var direct = SafeDecode(gray);
        if (direct.Count > 0) return direct;

        return TryVariants(gray);
    }

    private List<string> TryVariants(Mat gray)
    {
        List<Mat> variants;
        try { variants = ProduceEnhancements(gray); }
        catch { return []; }

        try
        {
            foreach (var variant in variants)
            {
                var hits = SafeDecode(variant);
                if (hits.Count > 0) return hits;
            }
            return [];
        }
        finally
        {
            foreach (var variant in variants) variant.Dispose();
        }
    }

    private static List<Mat> ProduceEnhancements(Mat gray)
    {
        List<Mat> variants = [];

        Mat equalized;
        using (var clahe = Cv2.CreateCLAHE(clipLimit: 3.0, tileGridSize: new Size(8, 8)))
        {
            equalized = new Mat();
            clahe.Apply(gray, equalized);
        }
        variants.Add(equalized);

        {
            var otsuClahe = new Mat();
            Cv2.Threshold(equalized, otsuClahe, 0, 255,
                ThresholdTypes.Binary | ThresholdTypes.Otsu);
            variants.Add(otsuClahe);
        }

        {
            var adaptive = new Mat();
            Cv2.AdaptiveThreshold(gray, adaptive, 255,
                AdaptiveThresholdTypes.GaussianC, ThresholdTypes.Binary, 25, 10);
            variants.Add(adaptive);
        }

        {
            var adaptiveClahe = new Mat();
            Cv2.AdaptiveThreshold(equalized, adaptiveClahe, 255,
                AdaptiveThresholdTypes.GaussianC, ThresholdTypes.Binary, 25, 10);
            variants.Add(adaptiveClahe);
        }

        {
            var otsu = new Mat();
            Cv2.Threshold(gray, otsu, 0, 255,
                ThresholdTypes.Binary | ThresholdTypes.Otsu);
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            var closed = new Mat();
            Cv2.MorphologyEx(otsu, closed, MorphTypes.Close, kernel);
            otsu.Dispose();
            variants.Add(closed);
        }

        {
            var blurred = new Mat();
            Cv2.GaussianBlur(gray, blurred, new Size(0, 0), 3);
            var sharpened = new Mat();
            Cv2.AddWeighted(gray, 1.5, blurred, -0.5, 0, sharpened);
            blurred.Dispose();
            variants.Add(sharpened);
        }

        return variants;
    }

    private static List<BarcodeFormat> ParseAllowedFormats(IEnumerable<string>? configured)
    {
        List<BarcodeFormat> result = [];
        if (configured is null) return result;

        foreach (var name in configured)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (Enum.TryParse<BarcodeFormat>(name.Trim(), ignoreCase: true, out var format))
                if (!result.Contains(format)) result.Add(format);
        }
        return result;
    }

    private static Mat ToGray(Mat color)
    {
        if (color.Channels() == 1) return color.Clone();
        var gray = new Mat();
        Cv2.CvtColor(color, gray, ColorConversionCodes.BGR2GRAY);
        return gray;
    }

    private List<string> SafeDecode(Mat image)
    {
        try
        {
            if (image is null || image.IsDisposed || image.Empty()) return [];

            if (!image.IsContinuous())
            {
                using var continuous = image.Clone();
                return DecodeRaw(continuous);
            }
            return DecodeRaw(image);
        }
        catch { return []; }
    }

    private List<string> DecodeRaw(Mat image)
    {
        var raw = _reader.DecodeMultiple(image);
        if (raw is null) return [];

        return [.. raw
            .Select(r => r.Text)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct()];
    }
}