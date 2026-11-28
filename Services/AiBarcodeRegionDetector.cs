using DocumentBarcodeScanner.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace DocumentBarcodeScanner.Services;

 

public sealed class AiBarcodeRegionDetector : IBarcodeRegionDetector, IDisposable
{
    private readonly InferenceSession? _session;
    private readonly ILogger<AiBarcodeRegionDetector> _logger;
    private readonly string? _inputName;
    private int _inputWidth;
    private int _inputHeight;
    private readonly float _confidenceThreshold;

    public bool IsAvailable => _session is not null;

    public AiBarcodeRegionDetector(
        string modelPath,
        int inputWidth,
        int inputHeight,
        float confidenceThreshold,
        ILogger<AiBarcodeRegionDetector> logger)
    {
        _logger = logger;
        _inputWidth = inputWidth;
        _inputHeight = inputHeight;
        _confidenceThreshold = confidenceThreshold;

        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
        {
            _logger.LogWarning(
                "AI barcode model not found at {Path}; AI detection disabled.",
                modelPath);
            return;
        }

        try
        {
            var options = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                InterOpNumThreads = 1,
                IntraOpNumThreads = 2
            };

            _session = new InferenceSession(modelPath, options);
            _inputName = _session.InputMetadata.Keys.First();

            var dims = _session.InputMetadata[_inputName].Dimensions;
            if (dims.Length == 4 && dims[2] > 0 && dims[3] > 0)
            {
                _inputHeight = dims[2];
                _inputWidth = dims[3];
            }

            _logger.LogInformation(
                "AI barcode detector loaded: {Path} (input {W}x{H})",
                modelPath, _inputWidth, _inputHeight);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load AI barcode model at {Path}", modelPath);
        }
    }

    public IReadOnlyList<Rect> DetectRegions(Mat image)
    {
        if (_session is null || _inputName is null || image.Empty())
            return [];

        try
        {
            var (resized, scale, padX, padY) = LetterboxResize(
                image, _inputWidth, _inputHeight);

            using var rgb = new Mat();
            Cv2.CvtColor(resized, rgb, ColorConversionCodes.BGR2RGB);
            var tensor = ToTensor(rgb);

            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor(_inputName, tensor)
            };

            using var results = _session.Run(inputs);

            // Log output shapes once per call (kept at Debug so it's quiet in production)
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                foreach (var r in results)
                {
                    _logger.LogDebug("ONNX output '{Name}': [{Dims}]",
                        r.Name, string.Join(",", r.AsTensor<float>().Dimensions.ToArray()));
                }
            }

            return ParseDetections(results, scale, padX, padY, image.Width, image.Height);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AI barcode detection failed.");
            return [];
        }
    }

    // ----------------------------------------------------------------
    // YOLO-style output parsing
    // ----------------------------------------------------------------

    private List<Rect> ParseDetections(
        IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs,
        float scale, int padX, int padY, int imageW, int imageH)
    {
        var regions = new List<Rect>();

        // Pull out the three named tensors. Match by name first, fall back to
        // positional heuristics if names differ from what we expect.
        Tensor<float>? boxes = null;
        Tensor<float>? objLogits = null;
        Tensor<float>? clsLogits = null;

        foreach (var o in outputs)
        {
            var t = o.AsTensor<float>();
            if (o.Name.Contains("box", StringComparison.OrdinalIgnoreCase))
                boxes = t;
            else if (o.Name.Contains("obj", StringComparison.OrdinalIgnoreCase))
                objLogits = t;
            else if (o.Name.Contains("cls", StringComparison.OrdinalIgnoreCase))
                clsLogits = t;
        }

        // Positional fallbacks by shape
        if (boxes is null || objLogits is null || clsLogits is null)
        {
            foreach (var o in outputs)
            {
                var t = o.AsTensor<float>();
                if (t.Dimensions.Length != 3) continue;

                if (t.Dimensions[2] == 4 && boxes is null)
                    boxes = t;
                else if (t.Dimensions[2] == 1 && objLogits is null)
                    objLogits = t;
                else if (t.Dimensions[2] >= 2 && clsLogits is null)
                    clsLogits = t;
            }
        }

        if (boxes is null || objLogits is null || clsLogits is null)
        {
            _logger.LogWarning(
                "Could not identify YOLO outputs by name or shape. Boxes={B}, Obj={O}, Cls={C}",
                boxes is not null, objLogits is not null, clsLogits is not null);
            return regions;
        }

        int count = boxes.Dimensions[1];
        int classCount = clsLogits.Dimensions[2];
        int accepted = 0;

        for (int i = 0; i < count; i++)
        {
            float objProb = Sigmoid(objLogits[0, i, 0]);

            // Find the max class probability (they're logits; apply sigmoid)
            float maxClsProb = 0f;
            for (int c = 0; c < classCount; c++)
            {
                float p = Sigmoid(clsLogits[0, i, c]);
                if (p > maxClsProb) maxClsProb = p;
            }

            float confidence = objProb * maxClsProb;
            if (confidence < _confidenceThreshold) continue;

            float x1 = boxes[0, i, 0];
            float y1 = boxes[0, i, 1];
            float x2 = boxes[0, i, 2];
            float y2 = boxes[0, i, 3];

            var rect = Unletterbox(x1, y1, x2, y2, scale, padX, padY, imageW, imageH);
            if (rect is null) continue;

            regions.Add(rect.Value);
            accepted++;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
            _logger.LogDebug("AI detected {Count} region(s) above threshold {T}",
                accepted, _confidenceThreshold);

        // Non-Maximum Suppression to remove overlapping duplicates
        return NonMaxSuppression(regions, 0.45f);
    }

    private static float Sigmoid(float x) => 1f / (1f + MathF.Exp(-x));

    private static Rect? Unletterbox(
        float x1, float y1, float x2, float y2,
        float scale, int padX, int padY, int imageW, int imageH)
    {
        int rx1 = (int)Math.Max(0, (x1 - padX) / scale);
        int ry1 = (int)Math.Max(0, (y1 - padY) / scale);
        int rx2 = (int)Math.Min(imageW, (x2 - padX) / scale);
        int ry2 = (int)Math.Min(imageH, (y2 - padY) / scale);

        if (rx2 <= rx1 || ry2 <= ry1) return null;

        int w = rx2 - rx1;
        int h = ry2 - ry1;

        // Reject tiny noise regions (less than 16 pixels on either axis)
        if (w < 16 || h < 8) return null;

        int padW = Math.Max(2, w / 20);
        int padH = Math.Max(2, h / 20);

        int fx = Math.Max(0, rx1 - padW);
        int fy = Math.Max(0, ry1 - padH);
        int fw = Math.Min(imageW - fx, w + padW * 2);
        int fh = Math.Min(imageH - fy, h + padH * 2);

        return new Rect(fx, fy, fw, fh);
    }

    private static List<Rect> NonMaxSuppression(List<Rect> regions, float iouThreshold)
    {
        // Sort by area descending (larger boxes first — usually the real barcode)
        var sorted = regions.OrderByDescending(r => r.Width * r.Height).ToList();
        var kept = new List<Rect>();

        foreach (var candidate in sorted)
        {
            bool overlaps = false;
            foreach (var existing in kept)
            {
                if (IoU(candidate, existing) > iouThreshold)
                {
                    overlaps = true;
                    break;
                }
            }
            if (!overlaps) kept.Add(candidate);
        }

        return kept;
    }

    private static float IoU(Rect a, Rect b)
    {
        int x1 = Math.Max(a.X, b.X);
        int y1 = Math.Max(a.Y, b.Y);
        int x2 = Math.Min(a.X + a.Width, b.X + b.Width);
        int y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);

        if (x2 <= x1 || y2 <= y1) return 0f;

        float intersection = (x2 - x1) * (y2 - y1);
        float union = a.Width * a.Height + b.Width * b.Height - intersection;
        return intersection / union;
    }

    // ----------------------------------------------------------------
    // Preprocessing
    // ----------------------------------------------------------------

    private static (Mat Mat, float Scale, int PadX, int PadY) LetterboxResize(
        Mat src, int targetW, int targetH)
    {
        float scale = Math.Min(
            (float)targetW / src.Width,
            (float)targetH / src.Height);

        int newW = (int)(src.Width * scale);
        int newH = (int)(src.Height * scale);
        int padX = (targetW - newW) / 2;
        int padY = (targetH - newH) / 2;

        using var resized = new Mat();
        Cv2.Resize(src, resized, new Size(newW, newH));

        var canvas = new Mat(targetH, targetW, src.Type(), new Scalar(114, 114, 114));
        var roi = new Rect(padX, padY, newW, newH);
        resized.CopyTo(canvas[roi]);

        return (canvas, scale, padX, padY);
    }

    private static DenseTensor<float> ToTensor(Mat rgb)
    {
        int height = rgb.Height;
        int width = rgb.Width;
        var tensor = new DenseTensor<float>([1, 3, height, width]);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var pixel = rgb.At<Vec3b>(y, x);
                tensor[0, 0, y, x] = pixel.Item0 / 255f;
                tensor[0, 1, y, x] = pixel.Item1 / 255f;
                tensor[0, 2, y, x] = pixel.Item2 / 255f;
            }
        }

        return tensor;
    }

    public void Dispose() => _session?.Dispose();
}