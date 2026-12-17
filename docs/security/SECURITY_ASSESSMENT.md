# Security assessment (Phase 8)

- **Date:** 2026-12-16
- **Scope:** `main` at 43b41f3 plus the Phase 8 changes: the Desktop app, the AdminTool, every library under `src/`, the CI workflow and the dependencies. The flight-command design is assessed separately in [the flight-command safety specification](../safety/FLIGHT_COMMAND_SAFETY_SPEC.md), because no command code exists yet.
- **Method:** each threat in blueprint 11.1 and each control in 11.2 was checked against the code and its tests. Findings are rated Critical, High, Medium or Low. Fixes made in this phase are listed in [REMEDIATION.md](REMEDIATION.md).

## Result

**There are no unresolved Critical findings**, which is the blueprint's Phase 8 acceptance condition. One High finding (S-1) is a design limit that needs an owner decision before password sign-in is used on a shared PC. It does not affect the current setup, where the owner chose automatic sign-in and everyone on the PC is the local administrator.

| ID | Finding | Rating | Status |
|---|---|---|---|
| S-1 | Any Windows user who can run the app can also edit its database file directly, so application roles are not a security boundary between Windows users | High | Owner decision (below) |
| S-2 | The data folder relies on the default `%ProgramData%` permissions until the installer sets restrictive ones | Medium | **Fixed in Phase 9**: the installer sets explicit permissions (ADR-0016). Every local user may change the shared data by design (ADR-0007), so S-1 still applies |
| S-3 | The database is not encrypted at rest. It holds password hashes, the audit log and flight tracks | Medium | Owner decision (below) |
| S-4 | No installer or update package exists yet, so nothing is signed | Medium | Phase 9 built the installer and a signing step (ADR-0016). **Open until the owner provides a code-signing certificate**; releases are unsigned and publish a SHA-256 checksum |
| S-5 | On a genuinely full disk, every signed-in action failed, including Stop recording | Medium (availability) | **Fixed** (R-2) |
| S-6 | A backup interrupted by a full disk left a half-written file that looked like a backup | Medium (integrity) | **Fixed** (R-3) |
| S-7 | No safety net existed if a future change logged a secret | Low | **Fixed** (R-1) |

## Threat by threat (blueprint 11.1)

| Threat | What protects against it | Evidence | Result |
|---|---|---|---|
| Unauthorised local account use | Argon2id hashes, lockout with increasing delay, idle and absolute session timeouts, manual lock | `Argon2idPasswordHasher`, `AuthenticationService`; `SecurityFlowTests`, `SecurityEdgeCaseTests` | OK when `SignInMode=Password`. With the owner's `Automatic` mode, the app opens as the local administrator by design (ADR-0012) |
| Privilege escalation between roles | Every service call is checked in the application layer and denied by default. Each role is tested against each operation | `AuthorizationService`, `RolePermissions`; `RolePermissionTests` (the whole matrix written out) | OK inside the app. **S-1** applies outside it |
| Malformed device or network input | Bounded frame and payload sizes, checksums, field validation, bounded channels, sequence and freshness checks | `TrigunSimDecoder`, `TelemetrySampleValidator`, `TelemetryConnectionManager`; `MalformedInputTests`, the damaged-replay theory, the soak tests | OK |
| Corrupt or malicious GIS or media files | Size and feature limits, CRS check, geometry validity, extension plus content check, never executed | `GeoJsonFileInspector`, `MapLayerService`; `MapLayerImportTests`, 400 seeded mutations | OK |
| Path traversal, unsafe imports | Paths are resolved under managed roots. Links, junctions and characters Windows treats specially are refused. Exports never overwrite | `ManagedFileStore`, `AppDataPaths`, `AppSettingsValidator` | OK |
| Database theft or unauthorised access | Default folder permissions only | — | **S-2, S-3** |
| Log leakage | Fixed log templates with no secrets or locations (all 17 templates reviewed). Configuration errors name the setting, never its value. A new masking enricher is the safety net | `TrigunLogging`, `SensitivePropertyMasker`; `TrigunLoggingTests` | OK (**S-7** fixed) |
| Tampered installers and updates | Not built yet | — | **S-4** |
| Replay or stale data shown as live | Freshness thresholds and stale markers. Replay is a separate source kind. The flight-command spec forbids commands from replay | `TelemetryState` (Stale validity), `SessionReplayService` | OK |
| Resource exhaustion | Bounded channels with counted drops, page size limits, file size limits, Argon2 parameter limits on stored hashes, a full-disk test | `PageRequest`, `FlightRecorder`; `StoragePressureTests` | OK (**S-5, S-6** fixed) |

## Blueprint 11.3 checklist

| Item | State |
|---|---|
| No committed secrets | ✔ `scripts/verify-environment.ps1` in CI, plus an architecture test for private-key material |
| `.env` ignored | ✔ `.gitignore` |
| `.env.example` placeholders only | ✔ |
| Production keys stored with Windows protection | — No production keys exist yet. The first will be the MAVLink signing key, which the safety spec requires to be stored with DPAPI |
| Password hashes use Argon2id | ✔ t=3, m=64 MiB, p=2, checked against the RFC 9106 vector |
| Authorization checked in the service layer | ✔ |
| SQL parameterized | ✔ All SQL uses parameters. The only interpolated SQL text is a constant column list (`SqliteFlightRecordRepository`) |
| File paths constrained | ✔ |
| GIS and media inputs size-limited | ✔ 50 MB and 100,000 features for GIS by default; 512 MB for replay files; 5 MB for mission files |
| Logs redact secrets | ✔ Templates reviewed, plus masking (R-1) |
| Installer signed | ✘ Signing step ready, waits for a certificate (S-4, ADR-0016) |
| Update packages verified | — No automatic updates; each release publishes `SHA256SUMS.txt` (ADR-0016) |
| Database backup/restore tested | ✔ `BackupRestoreTests`, plus the full-disk case (R-3) |
| Security tests run in CI | ✔ Every test runs on each push. `dotnet list package --vulnerable --include-transitive` fails the build on a known vulnerability |

## Dependencies

- **Vulnerabilities:** `dotnet list package --vulnerable --include-transitive` reports none for all 11 projects (2026-12-16). CI repeats the check on every push.
- **Licences:** all 45 runtime packages, including transitive ones, are MIT, Apache-2.0 or BSD-3-Clause. The bundled fonts are under the SIL OFL 1.1. All are recorded in `LICENSES.md`. None restricts redistribution, and none is copyleft.
- **Pinning:** every version is pinned centrally, and restores use `--locked-mode` against committed lock files.
- **Configuration sources:** the host is built with `DisableDefaults = true`, so the default sources are not added (all environment variables, command-line arguments, user secrets). Only the documented `APP_*` variables are read.

## Owner decisions

**S-1: application roles versus Windows users.** The app runs as whichever Windows user starts it, and it opens the shared database file directly. A Windows user who can run the app can therefore also open that file with another tool and, for example, change their own role. ADR-0009 hoped to keep ordinary Windows users to their Trigun account's permissions. The current design cannot fully do that. Options:

1. **Accept it (recommended for now).** Treat the app's accounts as accountability, meaning who did what, and not as a barrier between Windows users. This matches today's setup, which uses automatic sign-in as the local administrator. Document it in the user guide.
2. **A background Windows service owns the data.** The data folder becomes readable only by that service account, and the app talks to the service. This is a real security boundary, but it is a large architectural change (a new ADR and roughly a phase of work). It would be needed before password sign-in is relied on with untrusted users on one PC.

**S-3: encryption at rest.** Options: (a) rely on the Windows account, the folder permissions (Phase 9) and BitLocker on the PC (recommended); (b) encrypt the whole database with SQLCipher, which needs a key-management design and its own licence review.
