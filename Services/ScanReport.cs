using System.Text;
using DocumentBarcodeScanner.Models;

namespace DocumentBarcodeScanner.Services;

/// <summary>
/// Accumulates per-file scoring results for a single scan pass and writes
/// a CSV report plus a summary block. Thread-unsafe; one instance per pass.
/// </summary>
public sealed class ScanReport
{
    public sealed record Entry(
        string FileName,
        string? Expected,
        string? Extracted,
        ScanStage? Stage,
        bool? Matched,
        ProcessingOutcome Outcome);

    private readonly List<Entry> _entries = new();

    public void Add(Entry entry) => _entries.Add(entry);

    public int Total => _entries.Count;
    public int Scored => _entries.Count(e => e.Expected is not null);
    public int Matched => _entries.Count(e => e.Matched == true);
    public int WrongBarcode => _entries.Count(e => e.Matched == false && e.Extracted is not null);
    public int NothingExtracted => _entries.Count(e => e.Matched == false && e.Extracted is null);
    public int NoGroundTruth => _entries.Count(e => e.Expected is null);

    public int Success => _entries.Count(e => e.Outcome == ProcessingOutcome.Success);
    public int FailedNoBarcode => _entries.Count(e => e.Outcome == ProcessingOutcome.NoBarcodeFound);
    public int FailedMultiple => _entries.Count(e => e.Outcome == ProcessingOutcome.MultipleBarcodesFound);
    public int FailedFaulted => _entries.Count(e => e.Outcome == ProcessingOutcome.Faulted);
    public int Unsupported => _entries.Count(e => e.Outcome == ProcessingOutcome.UnsupportedFormat);

    public int StageCount(ScanStage stage) =>
        _entries.Count(e => e.Stage == stage);

    public string ToSummary()
    {
        var sb = new StringBuilder();
        var total = Total == 0 ? 1 : Total;

        sb.AppendLine();
        sb.AppendLine("=== Scan pass summary ===");
        sb.AppendLine($"Total files processed : {Total}");
        sb.AppendLine($"Successful            : {Success}  ({Percent(Success, total)})");
        sb.AppendLine($"Failed (no barcode)   : {FailedNoBarcode}");
        sb.AppendLine($"Failed (multiple)     : {FailedMultiple}");
        sb.AppendLine($"Failed (faulted)      : {FailedFaulted}");
        if (Unsupported > 0)
            sb.AppendLine($"Unsupported format    : {Unsupported}");
        sb.AppendLine();
        sb.AppendLine($"Ground-truth scoring  : {Scored} scored, {NoGroundTruth} without filename match");
        sb.AppendLine($"  Matched             : {Matched}  ({Percent(Matched, Scored == 0 ? 1 : Scored)} of scored)");
        sb.AppendLine($"  Wrong barcode       : {WrongBarcode}");
        sb.AppendLine($"  Nothing extracted   : {NothingExtracted}");
        sb.AppendLine();
        sb.AppendLine("Stage contribution (files where that stage produced the barcode):");
        sb.AppendLine($"  Direct              : {StageCount(ScanStage.Direct)}");
        sb.AppendLine($"  Enhanced            : {StageCount(ScanStage.Enhanced)}");
        sb.AppendLine($"  RegionOfInterest    : {StageCount(ScanStage.RegionOfInterest)}");
        sb.AppendLine($"  OcrFallback         : {StageCount(ScanStage.OcrFallback)}");
        sb.AppendLine();

        return sb.ToString();
    }

    public string ToCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("FileName,Expected,Extracted,Stage,Matched,Outcome");

        foreach (var e in _entries)
        {
            sb.Append(Escape(e.FileName)).Append(',');
            sb.Append(Escape(e.Expected)).Append(',');
            sb.Append(Escape(e.Extracted)).Append(',');
            sb.Append(Escape(e.Stage?.ToString())).Append(',');
            sb.Append(e.Matched?.ToString() ?? "").Append(',');
            sb.Append(Escape(e.Outcome.ToString()));
            sb.AppendLine();
        }

        return sb.ToString();
    }

    public async Task WriteCsvAsync(string path, CancellationToken ct = default)
    {
        await File.WriteAllTextAsync(path, ToCsv(), ct);
    }

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    private static string Percent(int part, int whole) =>
        $"{(100.0 * part / whole):F1}%";
}