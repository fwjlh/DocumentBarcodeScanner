namespace DocumentBarcodeScanner.Models;

public enum ProcessingOutcome
{
    Success,
    NoBarcodeFound,
    MultipleBarcodesFound,
    UnsupportedFormat,
    Faulted
}