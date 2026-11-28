using DocumentBarcodeScanner.Abstractions;
using DocumentBarcodeScanner.Models;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace DocumentBarcodeScanner.Services;

public sealed class CompositeBarcodeExtractor : IBarcodeExtractor
{
    private static readonly double[] SkewAngles = { -20, -15, -10, -5, 5, 10, 15, 20 };

    /// <summary>Upscale anything smaller than this before decoding.</summary>
    private const int MinLongEdge = 1500;

    /// <summary>
    /// Downscale anything larger than this before the sweep tiers. The sweep
    /// and enhancement tiers are too slow on 8MP+ images, and their
    /// heuristics work just as well at 200 DPI equivalent. Tier 1+2 still see
    /// the full-resolution image.
    /// </summary>
    private const int MaxLongEdgeForSweep = 1654;

    private const long MaxPixelsForSkewSweep = 4_000_000L;

    private readonly ZXingCppBarcodeExtractor _cppEngine;
    private readonly BarcodeExtractor _netEngine;
    private readonly IBarcodeRegionDetector _regionDetector;
    private readonly OcrBarcodeFallback _ocrFallback;
    private readonly ILogger<CompositeBarcodeExtractor> _logger;

    public CompositeBarcodeExtractor(
        ZXingCppBarcodeExtractor cppEngine,
        BarcodeExtractor netEngine,
        IBarcodeRegionDetector regionDetector,
        OcrBarcodeFallback ocrFallback,
        ILogger<CompositeBarcodeExtractor> logger)
    {
        _cppEngine = cppEngine;
        _netEngine = netEngine;
        _regionDetector = regionDetector;
        _ocrFallback = ocrFallback;
        _logger = logger;

        _logger.LogInformation(
            "Composite extractor ready: direct -> skew sweep -> enhancement sweep -> AI regions -> OCR. AI: {AI}, OCR: {OCR}",
            _regionDetector.IsAvailable, _ocrFallback.IsAvailable);
    }

    public BarcodeScanResult Extract(Stream imageStream)
    {
        using var ms = new MemoryStream();
        imageStream.CopyTo(ms);
        var bytes = ms.ToArray();

        bytes = EnsureMinimumResolution(bytes, MinLongEdge);

        // ---- TIER 1 & 2: direct decode at full resolution ----
        var direct = TryDirect(bytes);
        if (direct is not null) return direct;

        // Downscale for the slower sweep tiers
        var sweepBytes = EnsureMaximumResolution(bytes, MaxLongEdgeForSweep);

        // ---- TIER 2.5: skew sweep ----
        var skewed = TrySkewSweep(sweepBytes);
        if (skewed is not null) return skewed;

        // ---- TIER 2.75: enhancement sweep ----
        var enhanced = TryEnhancementSweep(sweepBytes);
        if (enhanced is not null) return enhanced;

        // ---- Prepare grayscale for AI + OCR tiers ----
        using var color = Cv2.ImDecode(sweepBytes, ImreadModes.Color);
        if (color.Empty())
            return BarcodeScanResult.Empty(ScanStage.OcrFallback);

        using var gray = new Mat();
        Cv2.CvtColor(color, gray, ColorConversionCodes.BGR2GRAY);

        // ---- TIER 3: AI region detection ----
        if (_regionDetector.IsAvailable)
        {
            var regions = _regionDetector.DetectRegions(gray);
            if (regions.Count > 0)
            {
                List<string> hits = [];
                foreach (var region in regions)
                {
                    using var roi = gray[region].Clone();

                    var cppHits = _cppEngine.DecodeRegion(roi);
                    if (cppHits.Count > 0) { hits.AddRange(cppHits); break; }

                    var netHits = _netEngine.DecodeRegion(roi);
                    if (netHits.Count > 0) { hits.AddRange(netHits); break; }
                }

                if (hits.Count > 0)
                {
                    var deduped = DedupePartialReads([.. hits.Distinct()]);
                    return new BarcodeScanResult(deduped, ScanStage.RegionOfInterest);
                }
            }
        }

        // ---- TIER 4: OCR fallback ----
        if (_ocrFallback.IsAvailable)
        {
            var recovered = _ocrFallback.TryRecoverBarcode(gray);
            if (!string.IsNullOrWhiteSpace(recovered))
                return new BarcodeScanResult([recovered], ScanStage.OcrFallback);
        }

        return BarcodeScanResult.Empty(ScanStage.OcrFallback);
    }

    // ----------------------------------------------------------------
    // Resolution management
    // ----------------------------------------------------------------

    private byte[] EnsureMinimumResolution(byte[] bytes, int minLongEdge)
    {
        using var original = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (original.Empty()) return bytes;

        int longEdge = Math.Max(original.Width, original.Height);
        if (longEdge >= minLongEdge) return bytes;

        double scale = (double)minLongEdge / longEdge;
        var size = new Size(
            (int)(original.Width * scale),
            (int)(original.Height * scale));

        using var upscaled = new Mat();
        Cv2.Resize(original, upscaled, size, interpolation: InterpolationFlags.Cubic);

        Cv2.ImEncode(".png", upscaled, out var upscaledBytes);

        _logger.LogInformation(
            "Upscaled {OriginalW}x{OriginalH} → {NewW}x{NewH} for decode",
            original.Width, original.Height, upscaled.Width, upscaled.Height);

        return upscaledBytes;
    }

    private byte[] EnsureMaximumResolution(byte[] bytes, int maxLongEdge)
    {
        using var original = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (original.Empty()) return bytes;

        int longEdge = Math.Max(original.Width, original.Height);
        if (longEdge <= maxLongEdge) return bytes;

        double scale = (double)maxLongEdge / longEdge;
        var size = new Size(
            (int)(original.Width * scale),
            (int)(original.Height * scale));

        using var downscaled = new Mat();
        Cv2.Resize(original, downscaled, size, interpolation: InterpolationFlags.Area);

        Cv2.ImEncode(".png", downscaled, out var downscaledBytes);

        _logger.LogInformation(
            "Downscaled {OriginalW}x{OriginalH} → {NewW}x{NewH} for sweep tiers",
            original.Width, original.Height, downscaled.Width, downscaled.Height);

        return downscaledBytes;
    }

    // ----------------------------------------------------------------
    // Tier 2.75 — Enhancement sweep
    // ----------------------------------------------------------------

    private BarcodeScanResult? TryEnhancementSweep(byte[] bytes)
    {
        using var original = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (original.Empty()) return null;

        using var gray = new Mat();
        Cv2.CvtColor(original, gray, ColorConversionCodes.BGR2GRAY);

        _logger.LogInformation(
            "Enhancement sweep on {W}x{H} image",
            gray.Width, gray.Height);

        var variants = ProduceEnhancementVariants(gray);

        int variantIndex = 0;
        foreach (var variant in variants)
        {
            variantIndex++;
            using (variant)
            {
                Cv2.ImEncode(".png", variant, out var variantBytes);

                using var s1 = new MemoryStream(variantBytes);
                var r1 = _cppEngine.Extract(s1);
                if (r1.Barcodes.Count > 0)
                {
                    _logger.LogInformation(
                        "Enhancement sweep SUCCESS at variant #{Index}: {Barcode}",
                        variantIndex, string.Join(",", r1.Barcodes));
                    return new BarcodeScanResult(
                        DedupePartialReads(r1.Barcodes), r1.StageThatSucceeded);
                }

                using var s2 = new MemoryStream(variantBytes);
                var r2 = _netEngine.Extract(s2);
                if (r2.Barcodes.Count > 0)
                {
                    _logger.LogInformation(
                        "Enhancement sweep SUCCESS at variant #{Index}: {Barcode}",
                        variantIndex, string.Join(",", r2.Barcodes));
                    return new BarcodeScanResult(
                        DedupePartialReads(r2.Barcodes), r2.StageThatSucceeded);
                }
            }
        }

        _logger.LogInformation("Enhancement sweep: no decode across {Count} variants",
            variantIndex);
        return null;
    }

    private static IEnumerable<Mat> ProduceEnhancementVariants(Mat gray)
    {
        // Variant 1: bilateral denoise + CLAHE
        {
            var denoised = new Mat();
            Cv2.BilateralFilter(gray, denoised, 9, 75, 75);
            var equalized = new Mat();
            using (var clahe = Cv2.CreateCLAHE(4.0, new Size(8, 8)))
                clahe.Apply(denoised, equalized);
            denoised.Dispose();
            yield return equalized;
        }

        // Variant 2: aggressive CLAHE
        {
            var equalized = new Mat();
            using (var clahe = Cv2.CreateCLAHE(6.0, new Size(8, 8)))
                clahe.Apply(gray, equalized);
            yield return equalized;
        }

        // Variant 3: adaptive threshold, fine block
        {
            var adaptive = new Mat();
            Cv2.AdaptiveThreshold(gray, adaptive, 255,
                AdaptiveThresholdTypes.GaussianC, ThresholdTypes.Binary, 11, 5);
            yield return adaptive;
        }

        // Variant 4: adaptive threshold, coarse block
        {
            var adaptive = new Mat();
            Cv2.AdaptiveThreshold(gray, adaptive, 255,
                AdaptiveThresholdTypes.GaussianC, ThresholdTypes.Binary, 51, 10);
            yield return adaptive;
        }

        // Variant 5: Otsu + horizontal close
        {
            var binary = new Mat();
            Cv2.Threshold(gray, binary, 0, 255,
                ThresholdTypes.Binary | ThresholdTypes.Otsu);
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 1));
            var closed = new Mat();
            Cv2.MorphologyEx(binary, closed, MorphTypes.Close, kernel);
            binary.Dispose();
            yield return closed;
        }

        // Variant 6: Otsu + vertical close
        {
            var binary = new Mat();
            Cv2.Threshold(gray, binary, 0, 255,
                ThresholdTypes.Binary | ThresholdTypes.Otsu);
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(1, 5));
            var closed = new Mat();
            Cv2.MorphologyEx(binary, closed, MorphTypes.Close, kernel);
            binary.Dispose();
            yield return closed;
        }

        // Variant 7: unsharp mask
        {
            var blurred = new Mat();
            Cv2.GaussianBlur(gray, blurred, new Size(0, 0), 2);
            var sharpened = new Mat();
            Cv2.AddWeighted(gray, 2.0, blurred, -1.0, 0, sharpened);
            blurred.Dispose();
            yield return sharpened;
        }

        // Variant 8: contrast stretch
        {
            var stretched = new Mat();
            Cv2.Normalize(gray, stretched, 0, 255, NormTypes.MinMax);
            yield return stretched;
        }
    }

    // ----------------------------------------------------------------
    // Direct
    // ----------------------------------------------------------------

    private BarcodeScanResult? TryDirect(byte[] bytes)
    {
        using (var s1 = new MemoryStream(bytes))
        {
            var r1 = _cppEngine.Extract(s1);
            if (r1.Barcodes.Count > 0)
                return new BarcodeScanResult(
                    DedupePartialReads(r1.Barcodes), r1.StageThatSucceeded);
        }

        using (var s2 = new MemoryStream(bytes))
        {
            var r2 = _netEngine.Extract(s2);
            if (r2.Barcodes.Count > 0)
                return new BarcodeScanResult(
                    DedupePartialReads(r2.Barcodes), r2.StageThatSucceeded);
        }

        return null;
    }

    // ----------------------------------------------------------------
    // Skew sweep
    // ----------------------------------------------------------------

    private BarcodeScanResult? TrySkewSweep(byte[] bytes)
    {
        using var original = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (original.Empty()) return null;

        if ((long)original.Width * original.Height > MaxPixelsForSkewSweep)
        {
            _logger.LogDebug(
                "Skipped skew sweep on oversized image ({W}x{H})",
                original.Width, original.Height);
            return null;
        }

        _logger.LogInformation(
            "Skew sweep: trying {Count} angles on {W}x{H} image",
            SkewAngles.Length, original.Width, original.Height);

        foreach (var angle in SkewAngles)
        {
            using var rotated = RotateImage(original, angle);

            Cv2.ImEncode(".png", rotated, out var rotatedBytes);

            using (var s1 = new MemoryStream(rotatedBytes))
            {
                var r1 = _cppEngine.Extract(s1);
                if (r1.Barcodes.Count > 0)
                {
                    _logger.LogInformation(
                        "Skew sweep SUCCESS at {Angle}° (ZXingCpp): {Barcode}",
                        angle, string.Join(",", r1.Barcodes));
                    return new BarcodeScanResult(
                        DedupePartialReads(r1.Barcodes), r1.StageThatSucceeded);
                }
            }

            using (var s2 = new MemoryStream(rotatedBytes))
            {
                var r2 = _netEngine.Extract(s2);
                if (r2.Barcodes.Count > 0)
                {
                    _logger.LogInformation(
                        "Skew sweep SUCCESS at {Angle}° (ZXing.Net): {Barcode}",
                        angle, string.Join(",", r2.Barcodes));
                    return new BarcodeScanResult(
                        DedupePartialReads(r2.Barcodes), r2.StageThatSucceeded);
                }
            }
        }

        _logger.LogInformation("Skew sweep: no decode at any angle");
        return null;
    }

    private static Mat RotateImage(Mat src, double angleDegrees)
    {
        double radians = angleDegrees * Math.PI / 180.0;

        double cos = Math.Abs(Math.Cos(radians));
        double sin = Math.Abs(Math.Sin(radians));

        int newWidth = (int)(src.Width * cos + src.Height * sin);
        int newHeight = (int)(src.Width * sin + src.Height * cos);

        var centre = new Point2f(src.Width / 2f, src.Height / 2f);
        var rotation = Cv2.GetRotationMatrix2D(centre, angleDegrees, 1.0);

        rotation.Set(0, 2, rotation.At<double>(0, 2) + (newWidth - src.Width) / 2.0);
        rotation.Set(1, 2, rotation.At<double>(1, 2) + (newHeight - src.Height) / 2.0);

        var dst = new Mat();
        Cv2.WarpAffine(src, dst, rotation, new Size(newWidth, newHeight),
            InterpolationFlags.Cubic,
            BorderTypes.Constant,
            new Scalar(255, 255, 255));

        return dst;
    }

    // ----------------------------------------------------------------
    // Partial-read deduplication
    // ----------------------------------------------------------------

    private static IReadOnlyList<string> DedupePartialReads(IReadOnlyList<string> barcodes)
    {
        if (barcodes.Count <= 1) return barcodes;

        var distinct = barcodes.Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count <= 1) return distinct;

        var filtered = new List<string>();
        foreach (var candidate in distinct)
        {
            bool isPartial = distinct.Any(other =>
                !string.Equals(candidate, other, StringComparison.Ordinal) &&
                other.Length > candidate.Length &&
                other.Contains(candidate, StringComparison.OrdinalIgnoreCase));

            if (!isPartial) filtered.Add(candidate);
        }

        return filtered.Count > 0 ? filtered : distinct;
    }
}