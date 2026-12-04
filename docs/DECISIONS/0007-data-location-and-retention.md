# ADR-0007: Data location and retention

- **Status:** Proposed, awaiting owner choice. Implemented with the recommended option; switching is a one-line default change.
- **Date:** 2026-12-04
- **Requirements:** blueprint 15.1, SEC-005, section 20 item 8

## Context

Phase 2 writes a database, logs and backups to disk, so it needs a data folder. The blueprint suggests machine-wide `%ProgramData%\TrigunAeroOS\` with `Data\`, `Maps\`, `Flights\`, `Media\` and `Logs\` subfolders, and asks the owner to choose per-user or machine-wide storage deliberately. The retention and backup policy is also an open owner decision.

Options put to the owner:

1. Shared folder for all Windows users on the PC (`%ProgramData%\TrigunAeroOS`), nothing auto-deleted. **Recommended.**
2. Separate folder per Windows user (`%LOCALAPPDATA%\TrigunAeroOS`), nothing auto-deleted.
3. Shared folder, with old flight telemetry deleted after a set age.

## Decision (provisional)

- **Root:** `%ProgramData%\TrigunAeroOS` in Production. In Development, `./data` under the working directory. `TrigunAeroOS:DataDirectory` (or `APP_DATA_DIRECTORY`) overrides both.
- **Layout:** `Data\`, `Logs\`, `Backups\`, `Flights\`, `Maps\`, `Media\` under the root (blueprint 15.1, plus `Backups\`).
- **Confinement:** the database path is relative to the root and may not escape it (no absolute paths, no `..`). Enforced in settings validation and again in `AppDataPaths`.
- **Retention:** operational data (missions, sessions, audit) is never deleted automatically. Log files are diagnostics and roll daily, kept for `LogRetentionDays` (default 31). Backups are kept until someone removes them.
- **Permissions:** the folders are created by the app if missing. Restrictive ACLs on the machine-wide folder are applied by the installer (Phase 9), because a normal user process cannot reliably lock down `%ProgramData%`.

## Why option 1

The blueprint plans application-level accounts and roles (IAM-001 to IAM-006) on one ground-station PC. That model assumes operators share one data store and are separated by application roles, not by Windows profiles. Keeping everything is the safe default until a retention policy exists.

## Consequences

To switch to per-user storage, change the Production default in `AppDataPaths.FromSettings` to `Environment.SpecialFolder.LocalApplicationData`. To add automatic retention, add a scheduled clean-up service with an audit event per deletion; nothing in the schema blocks it.
