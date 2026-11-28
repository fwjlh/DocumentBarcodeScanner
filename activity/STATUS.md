# Current Project Status

- Repository: `fwjlh/DocumentBarcodeScanner`
- Active branch: `main`
- Last updated: 2026-11-28

## Current state

- The root-level `_lookatme.Md` engineering guide has been added.
- The `activity/` directory is the project handover and action-history location.
- The initial guide addition and repository-target correction are recorded in `activity/2026-11-28-lookatme-rules.md`.
- The unrelated VytalSign repository was cleaned of the two files accidentally created during the earlier mistaken attempt.
- A provenance and engineering handover note now records the barcode-proofreading approach adopted by the separate `fwjlh/ZplStuff` project and the ZPL-specific improvements made there: `activity/2026-11-28-zplstuff-barcode-proofreading-adoption.md`.
- DocumentBarcodeScanner application code, configuration, dependencies and runtime architecture were not changed as part of that adoption note. ZplStuff does not reference DocumentBarcodeScanner at runtime; the repositories remain separate.

## Last completed commits

- Guide: `6ba1f606b886ae14793a92bbecaaed4d4cf0d8bd`
- Original activity entry: `d2c3d5b1fb23a48307f1812acc17a419c96bc9e2`
- ZplStuff adoption/provenance note: `4f50e85edc3855200dd7a8f3b90f7d8fbc252c84`
- This status update follows the adoption note.

## Verification

- Guide heading and requested rule coverage checked.
- Guide location and branch checked.
- Adoption note records the relevant scanner files, the adapted approach, ZplStuff's additional work and the boundary between the two repositories.
- This was documentation-only. No application source was changed and no build or automated tests were run.

## Next step

1. Read `_lookatme.Md` and the latest activity entries.
2. Inventory the existing application source, project configuration, and tests.
3. Establish a baseline build and test result before implementation work.
4. Record findings and the next concrete task in `activity/`.
