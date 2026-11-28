namespace DocumentBarcodeScanner.Models;

public sealed class AiBarcodeOptions
{
    public const string SectionName = "AiBarcodeDetection";

    /// <summary>Path to the barcode region ONNX model.</summary>
    public string ModelPath { get; set; } = string.Empty;

    /// <summary>Folder containing RapidOCR .onnx models (det + rec + cls).</summary>
    public string OcrModelFolder { get; set; } = string.Empty;

    public int InputWidth { get; set; } = 640;
    public int InputHeight { get; set; } = 640;
    public float ConfidenceThreshold { get; set; } = 0.35f;
}