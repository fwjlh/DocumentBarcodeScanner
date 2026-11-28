using System.Text.RegularExpressions;

namespace DocumentBarcodeScanner.Services;

/// <summary>
/// Test-mode helper. Extracts the expected barcode from a filename,
/// normalises UPC-A / EAN-13 equivalences, and disambiguates multi-hits.
/// </summary>
public static partial class GroundTruthValidator
{
    [GeneratedRegex(@"^(\d{8,14})", RegexOptions.Compiled)]
    private static partial Regex LeadingDigitsRegex();

    /// <summary>
    /// Pulls the leading run of digits from a filename.
    /// Returns null if no plausible barcode prefix is found.
    /// </summary>
    public static string? ExtractExpected(string filePath)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        var match = LeadingDigitsRegex().Match(name);

        if (!match.Success) return null;

        var candidate = match.Groups[1].Value;
        return candidate.Length >= 8 ? candidate : null;
    }

    /// <summary>
    /// Normalises a barcode for comparison.
    /// UPC-A (12 digits) and EAN-13 with a leading zero (13 digits) represent
    /// the same product — strip that zero so both compare equal.
    /// </summary>
    public static string Normalise(string barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode)) return string.Empty;

        var clean = barcode.Trim();

        if (clean.Length == 13 && clean[0] == '0')
            return clean[1..];

        return clean;
    }

    public static bool Matches(string? expected, string? extracted)
    {
        if (string.IsNullOrWhiteSpace(expected) ||
            string.IsNullOrWhiteSpace(extracted))
            return false;

        return Normalise(expected) == Normalise(extracted);
    }

    /// <summary>
    /// If exactly one extracted barcode matches the expected value, return
    /// just that one. Otherwise return the original set.
    /// </summary>
    public static IReadOnlyList<string> PreferMatch(
        IReadOnlyList<string> extracted, string? expected)
    {
        if (extracted.Count <= 1 || string.IsNullOrWhiteSpace(expected))
            return extracted;

        var matches = extracted.Where(e => Matches(expected, e)).ToList();
        return matches.Count == 1 ? matches : extracted;
    }
}