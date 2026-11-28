using DocumentBarcodeScanner.Abstractions;
using DocumentBarcodeScanner.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenCvSharp;
using ZXingCpp;

using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace DocumentBarcodeScanner.Services;

/// <summary>
/// Pure ZXingCpp decoder. No AI, no OCR, no region detection.
/// Orchestration is the composite's job.
/// </summary>
public sealed class ZXingCppBarcodeExtractor : IBarcodeExtractor
{
    private readonly ILogger<ZXingCppBarcodeExtractor> _logger;
    private readonly BarcodeReader _reader;

    public ZXingCppBarcodeExtractor(
        IOptions<ScannerOptions> options,
        ILogger<ZXingCppBarcodeExtractor> logger)
    {
        _logger = logger;
        var formatString = BuildFormatString(options.Value.AllowedBarcodeFormats);

        _reader = new BarcodeReader
        {
            Formats = string.IsNullOrEmpty(formatString)
                ? BarcodeFormat.All
                : BarcodeFormats.Parse(formatString),
            TryHarder = true,
            TryRotate = true,
            TryInvert = true,
            TryDownscale = true
        };

        if (_logger.IsEnabled(LogLevel.Information))
            _logger.LogInformation("ZXingCpp direct decoder configured: {Formats}",
                string.IsNullOrEmpty(formatString) ? "All" : formatString);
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

        var direct = DecodeMat(original);
        if (direct.Count > 0) return new(direct, ScanStage.Direct);

        var grayHits = DecodeMat(gray);
        if (grayHits.Count > 0) return new(grayHits, ScanStage.Direct);

        if (gray.Width > 2000 || gray.Height > 2000)
        {
            using var scaled = Downscale(gray, maxLongEdge: 1500);
            var scaledHits = DecodeMat(scaled);
            if (scaledHits.Count > 0) return new(scaledHits, ScanStage.Enhanced);
        }

        return BarcodeScanResult.Empty(ScanStage.Direct);
    }

    /// <summary>
    /// Exposed so the composite can invoke the raw decoder on sub-regions.
    /// </summary>
    public IReadOnlyList<string> DecodeRegion(Mat gray)
    {
        if (gray.Empty()) return [];
        return DecodeMat(gray);
    }

    private List<string> DecodeMat(Mat mat)
    {
        try
        {
            if (mat.Empty()) return [];

            using var gray = mat.Channels() == 1 ? mat.Clone() : ToGray(mat);
            using var continuous = gray.IsContinuous() ? null : gray.Clone();
            var source = continuous ?? gray;

            var iv = new ImageView(source.Data, source.Width, source.Height, ImageFormat.Lum);

            var results = new List<string>();
            foreach (var barcode in _reader.From(iv))
            {
                if (string.IsNullOrWhiteSpace(barcode.Text)) continue;
                if (BarcodeValidation.IsValid(barcode.Format, barcode.Text))
                    results.Add(barcode.Text);
            }

            return [.. results.Distinct()];
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ZXingCpp decode failed.");
            return [];
        }
    }

    private static string BuildFormatString(IEnumerable<string>? configured)
    {
        if (configured is null) return string.Empty;
        var names = new List<string>();
        foreach (var name in configured)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var normalised = name.Trim().Replace("_", "").ToUpperInvariant();
            var mapped = normalised switch
            {
                "UPCA" => "UPCA",
                "UPCE" => "UPCE",
                "EAN8" => "EAN8",
                "EAN13" => "EAN13",
                "CODE39" => "Code39",
                "CODE93" => "Code93",
                "CODE128" => "Code128",
                "ITF" => "ITF",
                "ITF14" => "ITF",
                "CODABAR" => "Codabar",
                "QRCODE" => "QRCode",
                "DATAMATRIX" => "DataMatrix",
                "PDF417" => "PDF417",
                "AZTEC" => "Aztec",
                _ => null
            };
            if (mapped is not null && !names.Contains(mapped))
                names.Add(mapped);
        }
        return string.Join(",", names);
    }

    private static Mat ToGray(Mat color)
    {
        if (color.Channels() == 1) return color.Clone();
        var gray = new Mat();
        Cv2.CvtColor(color, gray, ColorConversionCodes.BGR2GRAY);
        return gray;
    }

    private static Mat Downscale(Mat src, int maxLongEdge)
    {
        int longEdge = Math.Max(src.Width, src.Height);
        if (longEdge <= maxLongEdge) return src.Clone();
        double scale = (double)maxLongEdge / longEdge;
        var size = new Size((int)(src.Width * scale), (int)(src.Height * scale));
        var dst = new Mat();
        Cv2.Resize(src, dst, size, interpolation: InterpolationFlags.Area);
        return dst;
    }
}