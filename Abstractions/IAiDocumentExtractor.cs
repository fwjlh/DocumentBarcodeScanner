using DocumentBarcodeScanner.Models;

namespace DocumentBarcodeScanner.Abstractions;

/// <summary>
/// Future plug point for AI-based full-document extraction (VLMs like
/// Florence-2, PaddleOCR-VL, Qwen2-VL). Implementations can extract
/// barcodes, printed digits, or structured form fields.
/// Not yet wired into the pipeline — add when a model earns its place.
/// </summary>
public interface IAiDocumentExtractor
{
    bool IsAvailable { get; }
    Task<string?> ExtractBarcodeAsync(byte[] imageBytes, CancellationToken ct = default);
}