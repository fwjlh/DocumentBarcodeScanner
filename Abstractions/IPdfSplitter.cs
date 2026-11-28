namespace DocumentBarcodeScanner.Abstractions;

public interface IPdfSplitter
{
    /// <summary>
    /// Renders each page of a PDF as a separate image file in the output folder.
    /// Returns the paths of the rendered page images.
    /// </summary>
    IReadOnlyList<string> SplitToPageImages(string pdfPath, string outputFolder);
}