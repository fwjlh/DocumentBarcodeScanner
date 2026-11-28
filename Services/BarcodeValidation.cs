using System.Text.RegularExpressions;
using ZXingCpp;

namespace DocumentBarcodeScanner.Services;

/// <summary>
/// Shared barcode validation logic used by the ZXing, ZXingCpp, and OCR
/// extractors. Code 39 is treated specially because it has no checksum and
/// no fixed length — a 5-digit job number like "90399" is a perfectly valid
/// Code 39 reference.
/// </summary>
public static partial class BarcodeValidation
{
    /// <summary>
    /// Minimum length for a Code 39 value to be considered meaningful.
    /// Short internal references are common (job numbers, PO numbers).
    /// </summary>
    private const int MinCode39Length = 4;

    /// <summary>
    /// Minimum length for all other formats.
    /// </summary>
    private const int MinGenericLength = 8;

    /// <summary>Valid Code 39 character set (excluding start/stop asterisks).</summary>
    [GeneratedRegex(@"^[0-9A-Z\-. $/+%]+$", RegexOptions.Compiled)]
    private static partial Regex Code39CharsetRegex();

    /// <summary>
    /// Validates a barcode against its format's rules.
    /// </summary>
    public static bool IsValid(BarcodeFormat format, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        // Code 39 — no checksum, no fixed length. Accept anything long enough
        // to be a meaningful reference and made of legal Code 39 characters.
        if (format == BarcodeFormat.Code39)
            return IsValidCode39(text);

        // Everything else needs at least 8 characters
        if (text.Length < MinGenericLength) return false;

        if (format == BarcodeFormat.UPCA) return ValidateGtin(text, 12);
        if (format == BarcodeFormat.EAN13) return ValidateGtin(text, 13);
        if (format == BarcodeFormat.ITF) return ValidateGtin(text, 14);

        // Code128, Code93, Codabar, QR, DataMatrix, PDF417, Aztec etc.
        // have no universal checksum we can verify — accept after length check.
        return true;
    }

    /// <summary>
    /// Code 39 rules:
    ///   - Variable length, typically 1–43 characters
    ///   - Character set: 0-9, A-Z, space, and - . $ / + %
    ///   - Asterisks (*) are start/stop delimiters, not part of the value
    ///   - Optional mod-43 checksum, but not mandatory
    /// </summary>
    private static bool IsValidCode39(string text)
    {
        // Strip ZXing's sometimes-included asterisk delimiters
        var cleaned = text.Trim('*').Trim();

        if (cleaned.Length < MinCode39Length) return false;
        if (cleaned.Length > 43) return false;

        return Code39CharsetRegex().IsMatch(cleaned);
    }

    /// <summary>
    /// GTIN (UPC/EAN) modulo-10 check digit validation.
    /// Per GS1: starting at the rightmost data digit (just left of the check
    /// digit) and moving left, multiply by alternating weights of 3 and 1,
    /// beginning with 3.
    /// </summary>
    public static bool ValidateGtin(string barcode, int expectedLength)
    {
        if (barcode is null) return false;
        if (barcode.Length != expectedLength) return false;
        if (!barcode.All(char.IsDigit)) return false;

        int sum = 0;
        bool multiplyByThree = true;

        for (int i = barcode.Length - 2; i >= 0; i--)
        {
            int digit = barcode[i] - '0';
            sum += multiplyByThree ? digit * 3 : digit;
            multiplyByThree = !multiplyByThree;
        }

        int computedCheckDigit = (10 - (sum % 10)) % 10;
        int actualCheckDigit = barcode[^1] - '0';
        return computedCheckDigit == actualCheckDigit;
    }

    /// <summary>
    /// Convenience overload for OCR-recovered digits where we don't know
    /// the source format. Accepts standard GTIN lengths (12/13/14) and
    /// short Code 39-style references (5–7 digits) which are common on
    /// internal documents.
    /// </summary>
    public static bool IsValidUnknownFormat(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!text.All(char.IsDigit)) return false;

        return text.Length switch
        {
            // Short numeric reference (Code 39 style) — no checksum possible
            5 or 6 or 7 => true,

            // Standard GTIN lengths — checksum-validated
            12 => ValidateGtin(text, 12),
            13 => ValidateGtin(text, 13),
            14 => ValidateGtin(text, 14),

            // 8/9/10/11 and 15+ are almost always OCR partial reads or garbage
            _ => false
        };
    }
}