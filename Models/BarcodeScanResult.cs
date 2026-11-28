namespace DocumentBarcodeScanner.Models;

public sealed record BarcodeScanResult(
    IReadOnlyList<string> Barcodes,
    ScanStage StageThatSucceeded)
{
    public bool HasSingle => Barcodes.Count == 1;
    public bool HasMultiple => Barcodes.Count > 1;
    public bool HasNone => Barcodes.Count == 0;

    public static BarcodeScanResult Empty(ScanStage lastStage) =>
        new([], lastStage);
}

public enum ScanStage
{
    Direct,
    Enhanced,
    RegionOfInterest,
    OcrFallback
}