# Repository and environment review (blueprint section 22, first task)

**Date:** 4 December 2026 · **Scope:** the review the blueprint asks for before Phase 1, plus the Phase 1 plan.

## 1. Repository state found

The GitHub repository `trigun_aero_os` was empty: no commits, no branches, no files. There was no existing code, history, license, CI or conventions to preserve, so Phase 1 starts from a clean slate. A `main` branch with one empty commit was created so the Phase 1 work can be reviewed as a pull request.

## 2. Environment

| Item | Finding |
|---|---|
| Development host used for this work | Linux cloud container (Ubuntu 24.04) |
| .NET SDK | 10.0.115 (Ubuntu archive package); .NET 10 is the current LTS |
| Windows / WPF runtime | Not available here. WPF **compiles** on Linux with `EnableWindowsTargeting`, but the shell cannot run |
| PowerShell | Not available here. The `.ps1` scripts are exercised by CI on `windows-latest` |
| NuGet | Reachable; all packages restored from nuget.org |

**Verified locally:** restore, Release build with warnings as errors (0 warnings), `dotnet format --verify-no-changes`, and all non-UI tests.
**Verified only by CI (Windows):** the PowerShell scripts, the locked restore on Windows, and the vulnerable-package check.
**Not yet verified anywhere:** launching the WPF shell. It needs a Windows machine; `./scripts/run.ps1` does it.

## 3. Proposed structure

As in blueprint section 6, with two adjustments: only test projects that contain real tests exist now, and a `TrigunAeroOS.Architecture.Tests` project enforces layering and secret-policy rules. See the [README](../../README.md#repository-layout).

## 4. Prerequisites

Windows 11 x64 or Windows 10 22H2 x64 to run; .NET SDK 10.0.100+ (pinned by `global.json`); PowerShell 7.4+; Visual Studio 2022 17.14+ / 2026 or Rider.

## 5. Ambiguities and contradictions found, and how Phase 1 handles them

| # | Issue | Handling |
|---|---|---|
| 1 | Section 5.3 shows Desktop depending only on Application and Contracts, but a WPF app must compose Infrastructure services somewhere. | Desktop references Infrastructure, used only in `Composition/` (ADR-0002). |
| 2 | Section 10.1's `.env.example` includes `APP_ENVIRONMENT`. If `.env` could choose the environment, a stray file could switch an installed system into Development mode. | The environment comes only from the real process environment and defaults to Production. `.env` is read only in Development (ADR-0004). |
| 3 | Section 10.3 lists environment variables as a layer but does not say which ones. Reading every variable risks pulling secrets into configuration. | Only the documented `APP_*` variables are read (ADR-0004). |
| 4 | Section 6 lists seven test projects but also says not to create empty modules. | Test projects are created when the phase that needs them starts. |
| 5 | Serilog is in the stack, but file logging needs the data-directory decision (section 15.1, per-user vs machine-wide). | Phase 1 logs to the debugger only; Serilog arrives in Phase 2 (ADR-0003). |
| 6 | The repository has no license, and section 18 asks for redistribution review. | No LICENSE file is added. Treated as proprietary; only permissive dependencies until the owner decides (ADR-0006). |
| 7 | Section 4.1 says "pin dependency versions" and "commit lock files". | Central package management plus `packages.lock.json` and `--locked-mode` restore in CI (ADR-0003). |

## 6. Decisions needing the owner (section 20)

None block Phase 1. ADR-0006 records a clearly labelled, easy-to-reverse provisional default for each of the twelve. The ones that will matter soonest:

- **Phase 2:** data location (machine-wide `%ProgramData%` vs per-user) and the retention/backup policy.
- **Phase 3:** administrator recovery when the only admin forgets their password.
- **Phase 4:** the first vehicle/flight-controller family and documented protocol, and the first GIS formats.

## 7. Dependency and license concerns

Phase 1 adds only MIT and Apache-2.0 packages. The high-risk reviews are later: GDAL native drivers (mixed licenses), FFmpeg (LGPL/GPL and codec patents) and the Argon2id library choice. See [LICENSES.md](../../LICENSES.md).

## 8. Security risks in the development setup

| Risk | Mitigation in Phase 1 |
|---|---|
| Committing `.env`, keys, certificates or local databases with real data | `.gitignore` entries; `verify-environment.ps1` checks the Git index; an architecture test scans for private-key material |
| Secrets leaking through logs or error messages | Config and `.env` errors name the setting or line number, never the value; only allow-listed variables are read |
| A dev configuration reaching an installed system | Environment defaults to Production; `.env` and `appsettings.Development.json` are ignored outside Development |
| Supply-chain drift or vulnerable packages | Pinned versions, lock files, locked restore, NuGet audit, CI vulnerable-package check |
| Over-privileged CI | Workflow token is `contents: read`; no secrets are used |
| Third-party GitHub Actions | Only `actions/*` are used, pinned to major versions. Pinning to commit SHAs is recommended before release work. |

## 9. Phase 1 plan (delivered in this PR)

1. Solution with Domain, Contracts, Application, Infrastructure and Desktop projects.
2. Shared build settings: nullable, analyzers at `latest-recommended`, warnings as errors, code style enforced in build.
3. `.gitignore`, `.gitattributes`, `.editorconfig`, `.env.example`, `global.json`.
4. Safe configuration handling with startup validation, and tests for it.
5. Architecture and repository-policy tests.
6. Build, test, format, run and environment scripts.
7. CI on `windows-latest`.
8. ADRs 0001 to 0006, README, SECURITY.md, LICENSES.md.

## 10. Commands

```powershell
./scripts/verify-environment.ps1
./scripts/build.ps1 -Configuration Release -Locked
./scripts/format.ps1 -Verify
./scripts/test.ps1 -Configuration Release -NoBuild
./scripts/run.ps1
```
