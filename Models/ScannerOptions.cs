namespace DocumentBarcodeScanner.Models;

public sealed class ScannerOptions
{
    public const string SectionName = "ScannerSettings";

    public string TargetFolder { get; set; } = string.Empty;
    public string ProcessedFolder { get; set; } = string.Empty;
    public string FailedFolder { get; set; } = string.Empty;
    public int PollIntervalSeconds { get; set; } = 10;
    public int MaxRetries { get; set; } = 3;
    public bool RecurseSubfolders { get; set; } = false;
    public bool SkipDatabaseValidation { get; set; } = false;
    public bool CopyInsteadOfMove { get; set; } = false;

    /// <summary>
    /// Test-mode only. When true, the pipeline treats the leading digits of the
    /// filename as the expected barcode, scores every extraction against it,
    /// disambiguates false-multiples, and writes a CSV report.
    /// Set to false in production.
    /// </summary>
    public bool UseFilenameAsGroundTruth { get; set; } = false;

    /// <summary>
    /// When true, the pipeline processes Input once and then exits cleanly.
    /// Useful when Input is a fixed test corpus. When false, keeps watching.
    /// </summary>
    public bool OneShotMode { get; set; } = false;

    public List<string> AllowedBarcodeFormats { get; set; } =
    [
        "UPC_A", "EAN_13", "CODE_128", "CODE_39", "ITF"
    ];
}

public sealed class DatabaseOptions
{
    public const string SectionName = "StoredProcedures";
    public string ValidateBarcode { get; set; } = string.Empty;
}