namespace DocumentBarcodeScanner.Abstractions;

public interface IImageLoader
{
    /// <summary>
    /// Opens a file as a stream suitable for the barcode extractor.
    /// </summary>
    Stream OpenRead(string path);
}