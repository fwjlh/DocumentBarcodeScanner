using DocumentBarcodeScanner.Abstractions;

namespace DocumentBarcodeScanner.Services;

public sealed class OpenCvImageLoader : IImageLoader
{
    public Stream OpenRead(string path) => File.OpenRead(path);
}