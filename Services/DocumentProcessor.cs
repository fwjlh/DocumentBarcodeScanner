using System.Text;
using DocumentBarcodeScanner.Abstractions;
using DocumentBarcodeScanner.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DocumentBarcodeScanner.Services;

public sealed class DocumentProcessor : IDocumentProcessor
{
    private readonly IBarcodeExtractor _extractor;
    private readonly IBarcodeValidator _validator;
    private readonly IPdfSplitter _pdfSplitter;
    private readonly ITiffSplitter _tiffSplitter;
    private readonly IFileSystemService _fs;
    private readonly ILogger<DocumentProcessor> _logger;
    private readonly ScannerOptions _options;

    /// <summary>Per-pass report. Set by the pipeline; null disables scoring.</summary>
    public ScanReport? Report { get; set; }

    public DocumentProcessor(
        IBarcodeExtractor extractor,
        IBarcodeValidator validator,
        IPdfSplitter pdfSplitter,
        ITiffSplitter tiffSplitter,
        IFileSystemService fs,
        IOptions<ScannerOptions> options,
        ILogger<DocumentProcessor> logger)
    {
        _extractor = extractor;
        _validator = validator;
        _pdfSplitter = pdfSplitter;
        _tiffSplitter = tiffSplitter;
        _fs = fs;
        _options = options.Value;
        _logger = logger;
    }

    public bool CanProcess(string filePath) =>
        GetDocumentType(filePath) != DocumentType.Unsupported;

    public async Task<ProcessingOutcome> ProcessAsync(string filePath, CancellationToken ct = default)
    {
        try
        {
            return GetDocumentType(filePath) switch
            {
                DocumentType.Image => await ProcessSingleImageAsync(filePath, ct),
                DocumentType.Pdf => await ProcessMultipageAsync(filePath,
                                          (p, o) => _pdfSplitter.SplitToPageImages(p, o), ct),
                DocumentType.Tiff => await ProcessMultipageAsync(filePath,
                                          (p, o) => _tiffSplitter.SplitToPages(p, o), ct),
                _ => Unsupported(filePath)
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fault processing {File}", filePath);
            SafeMove(filePath, _options.FailedFolder);
            RecordScore(filePath, null, null, ProcessingOutcome.Faulted);
            return ProcessingOutcome.Faulted;
        }
    }

    private async Task<ProcessingOutcome> ProcessSingleImageAsync(string filePath, CancellationToken ct)
    {
        var expected = GetExpected(filePath);
        var result = ScanFile(filePath, expected);

        if (result.HasSingle)
        {
            var outcome = await HandleSingleAsync(filePath, result.Barcodes[0], discardPages: null, ct);
            RecordScore(filePath, expected, result.Barcodes[0], outcome, result.StageThatSucceeded);
            return outcome;
        }

        if (result.HasMultiple)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
                _logger.LogWarning("Multiple barcodes on {File}: {Barcodes}",
                    filePath, string.Join(",", result.Barcodes));

            SafeMove(filePath, _options.FailedFolder);
            RecordScore(filePath, expected, string.Join("|", result.Barcodes),
                ProcessingOutcome.MultipleBarcodesFound, result.StageThatSucceeded);
            return ProcessingOutcome.MultipleBarcodesFound;
        }

        if (_logger.IsEnabled(LogLevel.Warning))
            _logger.LogWarning("No barcode found on {File}", filePath);

        SafeMove(filePath, _options.FailedFolder);
        RecordScore(filePath, expected, null, ProcessingOutcome.NoBarcodeFound,
            result.StageThatSucceeded);
        return ProcessingOutcome.NoBarcodeFound;
    }

    private async Task<ProcessingOutcome> ProcessMultipageAsync(
        string filePath,
        Func<string, string, IReadOnlyList<string>> splitter,
        CancellationToken ct)
    {
        var tempFolder = Path.Combine(Path.GetTempPath(), $"scan_{Guid.NewGuid():N}");
        _fs.EnsureDirectory(tempFolder);

        IReadOnlyList<string> pages;
        try { pages = splitter(filePath, tempFolder); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Split failed for {File}", filePath);
            SafeMove(filePath, _options.FailedFolder);
            TryDeleteFolder(tempFolder);
            RecordScore(filePath, null, null, ProcessingOutcome.Faulted);
            return ProcessingOutcome.Faulted;
        }

        List<(string PagePath, BarcodeScanResult Result)> perPage = [];
        foreach (var page in pages)
            perPage.Add((page, ScanFile(page, null)));

        var allBarcodes = perPage.SelectMany(p => p.Result.Barcodes).Distinct().ToList();

        if (allBarcodes.Count == 1)
        {
            var outcome = await HandleSingleAsync(filePath, allBarcodes[0], tempFolder, ct);
            RecordScore(filePath, GetExpected(filePath), allBarcodes[0], outcome);
            return outcome;
        }

        if (allBarcodes.Count == 0)
        {
            _logger.LogWarning("No barcode found in any page of {File}", filePath);
            SafeMove(filePath, _options.FailedFolder);
            TryDeleteFolder(tempFolder);
            RecordScore(filePath, GetExpected(filePath), null, ProcessingOutcome.NoBarcodeFound);
            return ProcessingOutcome.NoBarcodeFound;
        }

        foreach (var (pagePath, result) in perPage)
        {
            if (result.HasSingle)
                await HandleSingleAsync(pagePath, result.Barcodes[0], discardPages: null, ct);
            else
                SafeMove(pagePath, _options.FailedFolder);
        }

        SafeMove(filePath, _options.ProcessedFolder);
        TryDeleteFolder(tempFolder);
        RecordScore(filePath, GetExpected(filePath),
            string.Join("|", allBarcodes), ProcessingOutcome.Success);
        return ProcessingOutcome.Success;
    }

    // ----------------------------------------------------------------
    // Scoring helpers
    // ----------------------------------------------------------------

    private string? GetExpected(string filePath) =>
        _options.UseFilenameAsGroundTruth
            ? GroundTruthValidator.ExtractExpected(filePath)
            : null;

    private BarcodeScanResult ScanFile(string filePath, string? expected)
    {
        using var stream = File.OpenRead(filePath);
        var result = _extractor.Extract(stream);

        // Disambiguate false-multiples when we have a ground-truth hint
        if (expected is not null && result.HasMultiple)
        {
            var filtered = GroundTruthValidator.PreferMatch(result.Barcodes, expected);
            if (filtered.Count != result.Barcodes.Count)
                result = new BarcodeScanResult(filtered, result.StageThatSucceeded);
        }

        return result;
    }

    private void RecordScore(
        string filePath,
        string? expected,
        string? extracted,
        ProcessingOutcome outcome,
        ScanStage? stage = null)
    {
        if (Report is null) return;

        bool? matched = null;
        if (expected is not null && extracted is not null)
            matched = GroundTruthValidator.Matches(expected, extracted);
        else if (expected is not null && extracted is null)
            matched = false;

        Report.Add(new ScanReport.Entry(
            Path.GetFileName(filePath),
            expected,
            extracted,
            stage,
            matched,
            outcome));

        // Only log failures and mismatches — successes go to CSV
        if (expected is not null && matched == false && _logger.IsEnabled(LogLevel.Warning))
        {
            var got = extracted ?? "(nothing)";
            _logger.LogWarning("SCORE FAIL {File} expected={Expected} got={Actual} stage={Stage}",
                Path.GetFileName(filePath), expected, got, stage);
        }
    }

    // ----------------------------------------------------------------
    // File delivery / helpers
    // ----------------------------------------------------------------

    private async Task<ProcessingOutcome> HandleSingleAsync(
        string filePath, string barcode, string? discardPages, CancellationToken ct)
    {
        var isKnown = await _validator.IsKnownAsync(barcode, ct);

        _fs.EnsureDirectory(_options.ProcessedFolder);

        var name = _fs.GetFileNameWithoutExtension(filePath);
        var ext = _fs.GetExtension(filePath);
        var safeBarcode = SanitiseForFileName(barcode);

        var newName = $"{name}_{safeBarcode}{ext}";
        var newPath = _fs.Combine(_options.ProcessedFolder, newName);

        if (_fs.FileExists(newPath))
        {
            newPath = _fs.Combine(_options.ProcessedFolder,
                $"{name}_{safeBarcode}_{Guid.NewGuid():N}{ext}");
        }

        DeliverFile(filePath, newPath);

        if (_logger.IsEnabled(LogLevel.Information))
            _logger.LogInformation("Scanned -> {NewName} (known={Known}, raw={Raw})",
                Path.GetFileName(newPath), isKnown, barcode);

        if (discardPages is not null)
            TryDeleteFolder(discardPages);

        return ProcessingOutcome.Success;
    }

    private void SafeMove(string filePath, string targetFolder)
    {
        try
        {
            _fs.EnsureDirectory(targetFolder);
            var dest = _fs.Combine(targetFolder,
                _fs.GetFileNameWithoutExtension(filePath) + _fs.GetExtension(filePath));

            if (_fs.FileExists(dest))
                dest = _fs.Combine(targetFolder,
                    $"{_fs.GetFileNameWithoutExtension(filePath)}_{Guid.NewGuid():N}{_fs.GetExtension(filePath)}");

            DeliverFile(filePath, dest);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to move {File} to {Folder}", filePath, targetFolder);
        }
    }

    private void DeliverFile(string source, string destination)
    {
        if (_options.CopyInsteadOfMove)
            _fs.Copy(source, destination);
        else
            _fs.Move(source, destination);
    }

    private static string SanitiseForFileName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "UNKNOWN";

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(value.Length);
        bool lastWasReplacement = false;

        foreach (var ch in value)
        {
            if (ch < 32 || Array.IndexOf(invalid, ch) >= 0)
            {
                if (!lastWasReplacement) { sb.Append('_'); lastWasReplacement = true; }
            }
            else
            {
                sb.Append(ch);
                lastWasReplacement = false;
            }
        }

        var cleaned = sb.ToString().Trim('_', ' ', '.');
        const int MaxTagLength = 80;
        if (cleaned.Length > MaxTagLength)
            cleaned = cleaned[..MaxTagLength].TrimEnd('_', ' ', '.');
        return string.IsNullOrEmpty(cleaned) ? "UNKNOWN" : cleaned;
    }

    private void TryDeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not delete temp folder {Folder}", folder); }
    }

    private ProcessingOutcome Unsupported(string filePath)
    {
        _logger.LogWarning("Unsupported file: {File}", filePath);
        RecordScore(filePath, null, null, ProcessingOutcome.UnsupportedFormat);
        return ProcessingOutcome.UnsupportedFormat;
    }

    private static DocumentType GetDocumentType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".webp" => DocumentType.Image,
            ".pdf" => DocumentType.Pdf,
            ".tif" or ".tiff" => DocumentType.Tiff,
            _ => DocumentType.Unsupported
        };
}