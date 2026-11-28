namespace DocumentBarcodeScanner.Abstractions;

public interface IProcessingPipeline
{
    Task RunAsync(CancellationToken cancellationToken = default);
}