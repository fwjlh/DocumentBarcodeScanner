using OpenCvSharp;

namespace DocumentBarcodeScanner.Abstractions;

public interface IBarcodeRegionDetector
{
    IReadOnlyList<Rect> DetectRegions(Mat image);
    bool IsAvailable { get; }
}