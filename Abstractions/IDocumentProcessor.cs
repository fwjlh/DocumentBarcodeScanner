using DocumentBarcodeScanner.Models;

namespace DocumentBarcodeScanner.Abstractions;

public interface IDocumentProcessor
{
    Task<ProcessingOutcome> ProcessAsync(string filePath, CancellationToken cancellationToken = default);
    bool CanProcess(string filePath);
}