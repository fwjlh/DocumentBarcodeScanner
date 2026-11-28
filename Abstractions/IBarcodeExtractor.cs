using DocumentBarcodeScanner.Models;

namespace DocumentBarcodeScanner.Abstractions;

public interface IBarcodeExtractor
{
    BarcodeScanResult Extract(Stream imageStream);
}