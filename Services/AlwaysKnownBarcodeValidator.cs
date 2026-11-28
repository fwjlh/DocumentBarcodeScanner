using DocumentBarcodeScanner.Abstractions;

namespace DocumentBarcodeScanner.Services;

/// <summary>
/// No-op validator used during dry runs. Every barcode is treated as known
/// so the pipeline exercises the full success path without touching SQL.
/// </summary>
public sealed class AlwaysKnownBarcodeValidator : IBarcodeValidator
{
    public Task<bool> IsKnownAsync(string barcode, CancellationToken cancellationToken = default)
        => Task.FromResult(true);
}