# 2026-11-28 — ZplStuff barcode proof-reading adoption and improvements

## Repositories

- Source project: [fwjlh/DocumentBarcodeScanner](https://github.com/fwjlh/DocumentBarcodeScanner)
- Adopting project: [fwjlh/ZplStuff](https://github.com/fwjlh/ZplStuff)
- Source branch: `main`
- Adopting branch: `main`

## Why this note exists

ZplStuff's barcode proof-reading feature was developed using the barcode-scanning work in DocumentBarcodeScanner as its starting point, as requested by the repository owner. This record acknowledges that project lineage and records the additional ZPL-specific work completed in ZplStuff so it is visible to anyone maintaining either repository.

The implementation in ZplStuff is a focused adaptation for rendered label verification. It is not a project reference to DocumentBarcodeScanner, and the two repositories remain independent.

## Scanner approach adopted

The relevant starting points in DocumentBarcodeScanner are:

- `Services/BarcodeExtractor.cs` — ZXing.Net decoding, multiple-format configuration, automatic rotation, harder decoding and inverted-image attempts.
- `Services/CompositeBarcodeExtractor.cs` — the broader staged image-decoding strategy and the principle of using more than one decoding/pre-processing approach when needed.
- `Services/ZXingCppBarcodeExtractor.cs` — an independent decoder engine in the scanner project.
- `Services/ScanReport.cs` — the existing emphasis on recording scan outcomes and producing a report.

ZplStuff currently uses ZXing.Net with the SkiaSharp binding for its own bounded, in-process image proof-reader. It uses multi-format decoding and `DecodeMultiple`, with automatic rotation, harder decoding and inverted-image attempts. It does not reference or call DocumentBarcodeScanner at runtime, and it does not currently port the scanner's complete composite/OpenCV/AI/OCR pipeline.

## Improvements implemented in ZplStuff

The following are ZPL-specific additions or adaptations made in ZplStuff after adopting the scanner approach:

1. **Bounded image input:** Base64 length, decoded byte length and image pixel count are checked before bitmap decoding.
2. **ZPL-aware expected values:** a separate Core extractor reads barcode expectations from ZPL commands rather than treating every decoded barcode as an unlabelled document scan.
3. **Format-aware comparison:** decoded symbology and value are compared with the expected ZPL barcode command and field data.
4. **One-to-one duplicate matching:** repeated identical barcode values are retained as separate physical detections and matched one-for-one. A previous de-duplication step was removed because it could collapse two distinct printed barcode instances into one.
5. **Honest uncertainty:** dynamic fields and unsupported or ambiguous command/encoding cases are reported as inconclusive rather than being guessed and incorrectly failed.
6. **ZPL data normalization:** support was added for QR mode prefixes, generated GTIN check digits, Zebra UPC-E zero-suppression rules, supported Code 128 mode-N selectors/invocations, and hexadecimal `^FH` data under documented `^CI13` (CP850), `^CI27` (Windows-1252) and `^CI28` (UTF-8) encodings.
7. **Whole-job checking:** every locally rendered label image is proof-read; Labelary pages are requested and proof-read individually, then aggregated by label.
8. **Useful outputs:** reports distinguish matched, missing, unexpected and inconclusive findings and can be exported as versioned JSON or CSV. CSV output includes spreadsheet-formula-injection protection.
9. **Regression coverage authored:** tests cover scanner input limits, decoding, duplicate occurrences, comparison outcomes, ZPL parsing/normalization, multi-label behaviour and report/export safeguards.

## Important boundaries

- These improvements currently live in ZplStuff. They have **not** been merged or copied back into DocumentBarcodeScanner.
- The two projects have different responsibilities: DocumentBarcodeScanner remains a general document/image scanning application; ZplStuff owns ZPL parsing, label rendering and comparison of rendered output against ZPL expectations.
- ZplStuff's image read-back is a digital image pre-check. It is not a calibrated physical barcode verifier and does not establish print quality or printer compatibility.
- ZplStuff's .NET build and automated tests have not yet been executed in the available development environment. The regression tests are present but must not be described as passing until run on a .NET 10 machine.
- This note records project provenance and engineering changes. It does not change either project's dependency graph or grant/restate a software licence.

## ZplStuff implementation references

- [BarcodeProofreader.cs](https://github.com/fwjlh/ZplStuff/blob/main/src/ZplStuff.Web/Proofreading/BarcodeProofreader.cs)
- [BarcodeProofreadComparator.cs](https://github.com/fwjlh/ZplStuff/blob/main/src/ZplStuff.Web/Proofreading/BarcodeProofreadComparator.cs)
- [ZPL expectation extractor](https://github.com/fwjlh/ZplStuff/blob/main/src/ZplStuff.Core/ZplBarcodeExpectationExtractor.cs)
- [Rendering and proof-reading documentation](https://github.com/fwjlh/ZplStuff/blob/main/docs/RENDERING.md)
- [ZplStuff activity log](https://github.com/fwjlh/ZplStuff/blob/main/activity/SESSION-LOG.md)

## Verification and commit

- Documentation-only update in DocumentBarcodeScanner.
- No scanner application source, configuration or dependency files were changed.
- No build or tests were run for this documentation-only update.
- The ZplStuff implementation and its unexecuted test status are described as recorded in ZplStuff on 2026-11-28.
