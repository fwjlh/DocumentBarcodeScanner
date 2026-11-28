# 2026-11-28 — Add project engineering rules

## Repository and branch

- Repository: `fwjlh/DocumentBarcodeScanner`
- Branch: `main`

## Action and reason

Added the root-level `_lookatme.Md` as the project's durable engineering and session-handover guide. It captures the requested source-size limits, nesting and function guidelines, typing requirements, code quality rules, testing expectations, and commit/push workflow.

The repository name is the first line. The supplied Windows folder path is intentionally omitted so the guide remains portable.

The previous attempt targeted `fwjlh/VytalSign` by mistake. Removed the two files created there (`VytalSign/_lookatme.Md` and `VytalSign/activity/2026-11-28-lookatme-rules.md`) so the requested material is not left in the unrelated repository. No existing VytalSign application files were changed.

Created this activity record in the correct repository so future sessions can see the correction and continue from the right project.

## Files changed in this repository

- Added: `_lookatme.Md`
- Added: `activity/2026-11-28-lookatme-rules.md`
- Added: `activity/STATUS.md` (session handover; committed immediately after this entry)

## Verification

- Confirmed the guide starts with `# DocumentBarcodeScanner`.
- Confirmed the requested engineering rules are present.
- Confirmed the local Windows path is absent.
- Confirmed the guide is at the repository root on `main`.
- This was a documentation-only change. Application build and tests were not run because no application source or executable behaviour changed.

## Commits

- Engineering guide: `6ba1f606b886ae14793a92bbecaaed4d4cf0d8bd`
- This activity entry and session status are committed separately; their commit identifiers are recorded in the final handover status.

## Next step

For the next session, read `activity/STATUS.md` and this entry first. Then inspect the current source and test inventory before making any implementation changes. Do not repeat repository setup or move files between repositories.
