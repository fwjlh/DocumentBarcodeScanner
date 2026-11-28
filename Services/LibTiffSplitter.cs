using BitMiracle.LibTiff.Classic;
using DocumentBarcodeScanner.Abstractions;
using Microsoft.Extensions.Logging;

namespace DocumentBarcodeScanner.Services;

public sealed class LibTiffSplitter : ITiffSplitter
{
    private readonly ILogger<LibTiffSplitter> _logger;

    public LibTiffSplitter(ILogger<LibTiffSplitter> logger) => _logger = logger;

    public IReadOnlyList<string> SplitToPages(string tiffPath, string outputFolder)
    {
        List<string> output = [];
        Directory.CreateDirectory(outputFolder);

        using var input = Tiff.Open(tiffPath, "r")
            ?? throw new InvalidOperationException($"Unable to open TIFF: {tiffPath}");

        int pageCount = input.NumberOfDirectories();
        if (_logger.IsEnabled(LogLevel.Debug))
            _logger.LogDebug("TIFF {File} has {Count} page(s)", tiffPath, pageCount);

        for (short i = 0; i < pageCount; i++)
        {
            if (!input.SetDirectory(i))
            {
                _logger.LogWarning("Could not set TIFF directory {Page} in {File}", i, tiffPath);
                continue;
            }

            var outPath = Path.Combine(outputFolder,
                $"{Path.GetFileNameWithoutExtension(tiffPath)}_page_{i + 1}.tif");

            using var pageOutput = Tiff.Open(outPath, "w")
                ?? throw new InvalidOperationException($"Unable to create TIFF: {outPath}");

            CopyDirectory(input, pageOutput);
            output.Add(outPath);

            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Extracted TIFF page {Page} to {Path}", i + 1, outPath);
        }

        return output;
    }

    private void CopyDirectory(Tiff source, Tiff dest)
    {
        // Copy the essential tags. Offset/count tags (STRIPOFFSETS, STRIPBYTECOUNTS,
        // TILE*) are intentionally omitted — WriteScanline/WriteDirectory rebuild them.
        // Compression is forced to NONE because we write decompressed scanlines back raw.
        CopyTag(source, dest, TiffTag.IMAGEWIDTH);
        CopyTag(source, dest, TiffTag.IMAGELENGTH);
        CopyTag(source, dest, TiffTag.BITSPERSAMPLE);
        CopyTag(source, dest, TiffTag.PHOTOMETRIC);
        CopyTag(source, dest, TiffTag.FILLORDER);
        CopyTag(source, dest, TiffTag.SAMPLESPERPIXEL);
        CopyTag(source, dest, TiffTag.ROWSPERSTRIP);
        CopyTag(source, dest, TiffTag.PLANARCONFIG);
        CopyTag(source, dest, TiffTag.ORIENTATION);
        CopyTag(source, dest, TiffTag.XRESOLUTION);
        CopyTag(source, dest, TiffTag.YRESOLUTION);
        CopyTag(source, dest, TiffTag.RESOLUTIONUNIT);
        CopyTag(source, dest, TiffTag.SAMPLEFORMAT);
        CopyTag(source, dest, TiffTag.COLORMAP);
        CopyTag(source, dest, TiffTag.EXTRASAMPLES);
        CopyTag(source, dest, TiffTag.IMAGEDEPTH);

        dest.SetField(TiffTag.COMPRESSION, Compression.NONE);

        var lengthField = source.GetField(TiffTag.IMAGELENGTH);
        if (lengthField is null || lengthField.Length == 0)
            throw new InvalidOperationException("TIFF missing IMAGELENGTH tag.");

        int height = lengthField[0].ToInt();
        int scanlineSize = source.ScanlineSize();
        var buffer = new byte[scanlineSize];

        for (int row = 0; row < height; row++)
        {
            if (source.ReadScanline(buffer, row))
                dest.WriteScanline(buffer, row);
        }

        dest.WriteDirectory();
    }

    private void CopyTag(Tiff source, Tiff dest, TiffTag tag)
    {
        try
        {
            var field = source.GetField(tag);
            if (field is null || field.Length == 0) return;

            var values = new object[field.Length];
            for (int i = 0; i < field.Length; i++)
                values[i] = field[i].Value!;

            dest.SetField(tag, values);
        }
        catch (Exception ex)
        {
            // Some tags are computed/read-only; ignore them.
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug(ex, "Skipped TIFF tag {Tag}", tag);
        }
    }
}