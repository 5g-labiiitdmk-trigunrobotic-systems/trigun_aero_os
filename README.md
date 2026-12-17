# Trigun AeroOS

Trigun AeroOS is an independently designed, offline-first Windows Ground Control Station (GCS) for authorised UAV operators and engineering teams. It is built in C# on .NET 10 with a WPF desktop shell, as a modular monolith.

> **Status: Phase 9 (deployment and release), version 0.9.0.** Install it from the repository's **Releases** page: see the [user guide](docs/USER_GUIDE.md), the [deployment guide](docs/deployment/DEPLOYMENT_GUIDE.md) and the [support diagnostics guide](docs/support/SUPPORT_DIAGNOSTICS_GUIDE.md).
>
> The repository holds the skeleton, configuration handling, quality gates and CI from Phase 1; the domain model, local SQLite storage, backup/restore, crash recovery and logging from Phase 2; local accounts, roles, permissions and an audit trail from Phase 3; from Phase 4 a receive-only telemetry pipeline fed by a built-in simulator and replay files, vehicle profiles with documented limits, mission validation and import/export, and GeoJSON map import; and from Phase 5 a crash-safe flight recorder, flight history, checksummed CSV and native exports, replay that cannot command anything, geofence checks in mission validation, a test-pattern video prototype, and a diagnostics snapshot; and from Phase 6 the screens, laid out from the owner's Mission Control mockup, opening as the local administrator with no sign-in screen; and from Phase 7 a test report, a defect list and a release candidate (see [docs/testing](docs/testing/TEST_REPORT.md)); and from Phase 8 a security assessment, a performance report and a remediation record (see [docs/security](docs/security/SECURITY_ASSESSMENT.md)); and from Phase 9 a self-contained Windows installer, installer tests on a clean machine, and a release workflow ([ADR-0016](docs/DECISIONS/0016-windows-installer-and-releases.md)). Since then: a read-only MAVLink link to real ArduPilot and PX4 drones over a serial/USB telemetry radio or UDP, and flight-control buttons plus gamepad support that fly the built-in simulator only ([ADR-0017](docs/DECISIONS/0017-read-only-mavlink-and-simulator-controls.md), [COMPATIBILITY.md](docs/COMPATIBILITY.md)). An OpenStreetMap street map with an offline tile cache, and a Clear path button ([ADR-0018](docs/DECISIONS/0018-street-map-tiles.md)). Commands to real vehicles wait for the owner's approval of the [flight-command safety specification](docs/safety/FLIGHT_COMMAND_SAFETY_SPEC.md).
>
> Why each change was made is recorded in [`CLAUDE_LOG.md`](CLAUDE_LOG.md).

The architecture source of truth is the *Trigun AeroOS Technical Architecture & Engineering Specification* (v1.0). Decisions taken while implementing it are recorded in [`docs/DECISIONS`](docs/DECISIONS).

## Prerequisites

| Need | Version | Notes |
|---|---|---|
| Windows | 11 x64, or 10 22H2 x64 | Required to **run** the WPF shell. Provisional, see [ADR-0006](docs/DECISIONS/0006-provisional-defaults-for-open-owner-decisions.md). |
| .NET SDK | 10.0.100 or later 10.0 feature band | Pinned in [`global.json`](global.json). |
| PowerShell | 7.4+ | For the scripts in [`scripts/`](scripts). |
| IDE (optional) | Visual Studio 2022 17.14+ / Visual Studio 2026, or JetBrains Rider | |

The solution also builds on Linux and macOS, and the non-UI tests run there; only the desktop shell needs Windows.

## Getting started

```powershell
./scripts/verify-environment.ps1     # checks SDK and secret hygiene; changes nothing
./scripts/build.ps1                  # restore pinned packages and build (warnings are errors)
./scripts/test.ps1                   # run all tests
./scripts/format.ps1                 # apply formatting; -Verify to check only
Copy-Item .env.example .env          # optional, development values only
./scripts/run.ps1                    # start the shell in Development mode (Windows)
./scripts/package.ps1                # build the installer (Windows, needs Inno Setup 6)
```

To publish a release, add `docs/release/RELEASE_NOTES_<version>.md`, then push a tag such as `v0.9.0` (or `v0.9.0-rc.1` for a pre-release), or run the **Release** workflow by hand. It runs every test and the installer test before anything is published.

The equivalent `dotnet` commands are `dotnet build TrigunAeroOS.sln`, `dotnet test TrigunAeroOS.sln` and `dotnet format TrigunAeroOS.sln --verify-no-changes`.

## Repository layout

```text
src/
  TrigunAeroOS.Domain/          entities and invariants (no framework dependencies)
  TrigunAeroOS.Contracts/       DTOs, events, versioned data formats
  TrigunAeroOS.Application/     use cases, authorization, interfaces to infrastructure
  TrigunAeroOS.Infrastructure/  configuration, persistence, transports, OS integration
  TrigunAeroOS.Desktop/         WPF shell and composition root (Windows only)
  TrigunAeroOS.AdminTool/       offline administrator password recovery (needs Windows admin rights)
tests/
  TrigunAeroOS.Architecture.Tests/   layering rules and repository secret policy
  TrigunAeroOS.Domain.Tests/         entity rules
  TrigunAeroOS.Application.Tests/
  TrigunAeroOS.Infrastructure.Tests/ configuration, SQLite (real files), backup/restore, logging,
                                     password hashing, and end-to-end sign-in and permission flows
config/      appsettings.json and appsettings.Development.json
docs/        architecture, decision records, reviews
installer/   Inno Setup script and third-party notices for the installer
scripts/     build, test, format, run, package, installer test and environment checks
```

More projects (Integration, Security, Desktop UI and Performance tests) are added when the phase that needs them starts, rather than created empty.

## Configuration and secrets

Non-secret settings live in `config/appsettings*.json`. Application data (database, logs, backups) lives under `%ProgramData%\TrigunAeroOS` in Production and `./data` in Development; see [docs/DATABASE.md](docs/DATABASE.md). For local development you can copy `.env.example` to `.env`; the `.env` file is Git-ignored and is read only when the real process environment sets `APP_ENVIRONMENT=Development`. Secrets never go in configuration files or `.env`; production secrets use Windows DPAPI / Credential Manager. Details are in [ADR-0004](docs/DECISIONS/0004-configuration-and-secrets.md) and [SECURITY.md](SECURITY.md).

## Accounts and sign-in

There is no default account. On first start the application asks for the first administrator's username and password; that administrator then creates the other users, each with a temporary password they must change at first sign-in. Roles and what each may do are listed in [ADR-0009](docs/DECISIONS/0009-authentication-and-authorization.md). The session locks after 15 minutes without input and ends 12 hours after sign-in.

If every administrator is locked out, close the application, open a Command Prompt with **Run as administrator**, and run:

```powershell
TrigunAeroOS.AdminTool reset-admin-password <username>
```

It asks for a temporary password at a hidden prompt, re-enables the account, and records the reset in the audit log. You will be asked to choose a new password at the next sign-in.

## Scope guardrails

- No flight-control or vehicle-command features without a separately approved safety specification.
- No AeroGCS Defence source code, branding, assets, private APIs or data. Trigun AeroOS is independently designed.
- The UI is a minimal engineering shell until the separate UI/UX specification is approved ([docs/UI_UX_SPECIFICATION_TODO.md](docs/UI_UX_SPECIFICATION_TODO.md)).
