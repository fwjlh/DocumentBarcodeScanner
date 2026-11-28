namespace DocumentBarcodeScanner.Abstractions;

public interface ITiffSplitter
{
    /// <summary>
    /// Splits a multipage TIFF into single-page TIFFs in the output folder.
    /// Returns the paths of the new page files.
    /// </summary>
    IReadOnlyList<string> SplitToPages(string tiffPath, string outputFolder);
}