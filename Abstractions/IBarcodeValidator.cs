namespace DocumentBarcodeScanner.Abstractions;

public interface IBarcodeValidator
{
    Task<bool> IsKnownAsync(string barcode, CancellationToken cancellationToken = default);
}