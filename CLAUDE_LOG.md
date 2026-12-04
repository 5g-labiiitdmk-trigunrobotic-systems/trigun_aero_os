# Claude engineering log

This log records how Claude approached each task in this repository and why each change was made. It complements the other records: the ADRs in [`docs/DECISIONS`](docs/DECISIONS) hold the formal decisions, and Git holds the line-by-line diff. This file explains the reasoning that joins them.

**How entries work**

- There is one entry per task, oldest first. Each task is one phase of the blueprint unless noted.
- Each entry has five parts: approach, changes with their justification, verification, deviations from the blueprint, and open items.
- "Blueprint" means *Trigun AeroOS Technical Architecture & Engineering Specification v1.0*. Requirement IDs such as MIS-008 refer to it.
- The log is updated in the same pull request as the code it describes.

---

## Entry 1: Repository review and Phase 1 (project setup)

**Date:** 2026-12-04 · **PR:** [#1](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/pull/1) (commit `05c30b4`) · **Asked for:** "build it only one task at a time"

### Approach

1. **Read the whole blueprint first.** Section 22 says not to start implementation before reviewing the repository and environment. The owner's "build it" counted as approval of the architecture. "One task at a time" meant doing the review plus Phase 1, opening a PR, and stopping.
2. **Inspect before changing.** The GitHub repository was completely empty, with no commits or branches, so there were no conventions to preserve. I created `main` with one empty commit so the work could be reviewed as a pull request.
3. **Check what the environment can and cannot prove.** The work ran in a Linux container. WPF only runs on Windows, and PowerShell was not available there. So I set things up to compile everything on Linux, run every non-UI test on Linux, and let Windows CI verify the rest. I said plainly what was not verified, which is launching the window.
4. **Keep it small.** The blueprint warns against creating empty modules. I created only the five layer projects and the test projects that hold real tests, with just enough real code (configuration, validation, build info) to exercise the build, analyzers and CI end to end.

### Changes and justification

| Area | What | Why |
|---|---|---|
| `TrigunAeroOS.sln`, `src/*` | Domain, Contracts, Application, Infrastructure (`net10.0`) and Desktop (`net10.0-windows`, WPF) | The blueprint's layering (5.2, 5.3). Core layers target plain `net10.0` so their tests run on any OS. |
| `global.json` | SDK 10.0.100, `rollForward: latestFeature` | Pins .NET 10 LTS (4.1) while allowing patch and feature updates within 10.0. |
| `Directory.Build.props` | Nullable, analyzers at `latest-recommended`, code style in build, warnings as errors, deterministic builds, `EnableWindowsTargeting` | The Definition of Done says "no unexplained warnings" (13.5). Windows targeting lets the WPF project compile on Linux. |
| `Directory.Packages.props` + `packages.lock.json` | Central versions and committed lock files; NuGet audit | 4.1 version policy: "pin dependency versions; commit lock files". |
| `.editorconfig`, `.gitattributes` | Style rules; security analyzers (CA2100 SQL injection and others) as errors; LF line endings | Consistent formatting on Windows and Linux. CA2100 backs the "parameterized SQL only" rule. |
| `.gitignore`, `.env.example` | Ignores `.env`, keys, certificates and local databases; example has placeholders only | Blueprint 10.1 and the 11.3 checklist. |
| `Infrastructure/Configuration/*` | Layered configuration; strict `.env` parser; allow-list of `APP_*` variables | 10.1 to 10.3. The parser never expands variables and never echoes content in errors, so a malformed secret cannot reach logs. |
| `AppConfigurationBuilder.ResolveEnvironment` | The environment comes **only** from the real process variable, and defaults to Production | The blueprint's example puts `APP_ENVIRONMENT` in `.env`. That would let a stray file switch an installed system into Development mode, so I closed that gap (ADR-0004). |
| `Application/Settings/AppSettingsValidator` | Validates settings at startup; messages name the setting, never the value | 10.1 "fail with a safe, clear error". |
| `Application/Diagnostics`, `Infrastructure/Diagnostics` | `IApplicationInfoProvider` | APP-007 version and build information. |
| `Desktop/*` | Generic host, DI, one window showing version and environment, no commands | Section 21: minimal shell only. Guardrail: no flight-control features. |
| `tests/Architecture.Tests` | Layering rules; repository secret policy (gitignore, `.env.example` keys, private-key scan) | Turns the architecture rules and the "no secrets" acceptance criterion into tests that fail the build. |
| `scripts/*.ps1` | `verify-environment`, `build`, `test`, `format`, `run` | Phase 1 deliverable. CI calls the same scripts, so local and CI builds match. |
| `.github/workflows/ci.yml` | `windows-latest`: secret check, locked restore, build, format, tests, vulnerable-package check; read-only token | Phase 1 acceptance: "Tests run in CI". Windows is needed for WPF. |
| `docs/` | Review, architecture overview, ADR-0001 to 0006, UI/UX placeholder; README, SECURITY, LICENSES | 22's review deliverable; ADRs keep decisions separate from assumptions (section 2). |

### Verification

- Linux: Release build with 0 warnings; `dotnet format --verify-no-changes` clean; 43 tests passed.
- Windows CI (`windows-latest`): passed, covering the scripts, the locked restore, format, tests and the vulnerable-package check.
- Not verified: launching the WPF window, which needs a Windows PC (`./scripts/run.ps1`).

### Deviations from the blueprint

- Desktop references Infrastructure, but only inside `Composition/`. A WPF app has to build its services somewhere (ADR-0002).
- `APP_ENVIRONMENT` was removed from `.env.example` (ADR-0004).
- Test projects are created only when they hold tests.
- Serilog was deferred to Phase 2, because file logging needed the data-folder decision.

### Open items handed to the owner

- The section 20 decisions, with provisional defaults in ADR-0006.

---

## Entry 2: Phase 2 (database and backend foundation)

**Date:** 2026-12-04 · **PR:** [#1](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/pull/1), added as new commits because PR #1 was not merged yet · **Asked for:** "lets go to next phase then create a claude log file …"

### Approach

1. **Scope.** The blueprint's Phase 2 deliverables are domain entities, a SQLite connection and migration strategy, repositories, transaction handling, and backup/restore tests. Acceptance requires three things: CRUD and integrity tests pass, data survives a restart, and recovery behaviour is documented. I built exactly those, for the entities that later phases depend on first: users, vehicle profiles, missions with waypoints, flight sessions and audit events. Tables for geofences, map layers, telemetry, media and user sessions wait for their own phases, so each migration matches real code.
2. **The one owner decision Phase 2 needs** is where data lives and how long it is kept. I asked it with a recommendation: a shared `%ProgramData%` folder, with nothing deleted automatically. I built on that recommendation while waiting, because switching later is a one-line change (ADR-0007).
3. **Defence in depth for data rules.** Every invariant lives in the domain entity, which is the primary check. It is repeated as a SQL `CHECK` constraint, so code that bypasses the domain still cannot write bad rows. Rows are checked a third time when read back, so corrupt rows are reported rather than trusted.
4. **No new dependency without a reason.** I wrote the SQL by hand instead of adding Dapper or an ORM. Five small tables do not justify another package, and explicit SQL keeps every statement reviewable.
5. **Test against real SQLite files**, not mocks. Restart, backup/restore, WAL mode, triggers and foreign keys only mean something against the real engine. Every test gets its own temporary folder.

### Changes and justification

**Domain** (`src/TrigunAeroOS.Domain`)

| File | What | Why |
|---|---|---|
| `Common/Guard.cs`, `DomainValidationException.cs` | Shared checks for required text, length, control characters, non-empty ids, UTC-only timestamps and defined enum values | One consistent rule set. Error messages never include user values, so they are safe to log (SEC-008). |
| `Common/GeoCoordinate.cs` | WGS 84 lat/lon value type, range-checked, finite only | MIS-004 coordinate validation. The blueprint warns not to invent flight limits (7.4), so only the legal numeric range is checked. |
| `Users/User.cs`, `UserRole.cs` | Account with case-insensitive unique username, display name, role, active flag | IAM-001, 002 and 004. No password field yet, because hashing is Phase 3 and adding a column before the code would invite misuse. |
| `Vehicles/VehicleProfile.cs` | Name, free-text type, optional protocol id | VEH-001. Vehicle families and protocols are undecided (ADR-0006), so these are labels, not enums, to avoid inventing a compatibility list. |
| `Missions/Mission.cs`, `Waypoint.cs`, `AltitudeReference.cs`, `MissionStatus.cs` | Ordered waypoints; insert, move, replace and remove; archive (read-only); duplicate; schema version; 10,000-waypoint engineering cap | MIS-001 to 003. An altitude without a reference is ambiguous, so the type requires both or neither. There is deliberately **no "Ready" status** until the Phase 4 validation framework exists, so nothing can be marked ready unvalidated (MIS-008). |
| `FlightSessions/FlightSession.cs` + enums | Explicit transition table (Recording → Completed/Interrupted, Interrupted → Recovered/Corrupt, …); end never before start; source fixed at creation | Blueprint 7.2 prefers explicit state machines to loose flags. 7.7 requires that replay or simulator data is never confused with live data, so the source cannot change. |
| `Audit/AuditEvent.cs` | Dotted lower-case event codes, optional user, JSON-object details up to 8 KB | MIS-007, SEC-007. Codes are machine-friendly, and size and shape limits stop the audit table becoming a dumping ground. |

**Application** (`src/TrigunAeroOS.Application`)

| File | What | Why |
|---|---|---|
| `Abstractions/Persistence/Repositories.cs` | Repository interfaces per aggregate; `MissionSummary` for list views | 9.1 interface style. Lists return summaries so they never load every waypoint. |
| `IUnitOfWork.cs` | One transaction shared by all repositories; dispose without commit rolls back | 5.2 puts transaction boundaries in the application layer. A mission change and its audit event must commit together. |
| `PageRequest.cs` | Offset/limit with a hard cap of 500 | 7.9: paging for large result sets. |
| `PersistenceException.cs` | Error kinds: Duplicate, MissingReference, NotFound, Busy, Corrupt | Callers can react, for example "username taken", without knowing SQLite error codes. |
| `IDatabaseMaintenance.cs` | Initialize, integrity check, backup, restore | APP-005 migrations and the Phase 2 backup/restore deliverable. |
| `FlightLogs/FlightSessionRecoveryService.cs` | At startup, marks every session still `Recording` as `Interrupted` and writes an audit event in the same transaction | LOG-004 and APP-006. Recording only happens inside a running app, so a `Recording` row at startup is certainly stale. |
| `Settings/AppSettings*.cs` | Adds `DataDirectory` and `LogRetentionDays`; the database path must be relative with no `..` | SEC-005: files confined to managed storage. |

**Infrastructure** (`src/TrigunAeroOS.Infrastructure`)

| File | What | Why |
|---|---|---|
| `Persistence/Migrations/0001_initial_schema.sql` | `STRICT` tables, `CHECK` constraints, foreign keys, the blueprint 8.4 indexes, and append-only triggers on `audit_events` | 8.1 and 8.4 constraints. The triggers mean even raw SQL cannot alter audit history. |
| `Persistence/Sqlite/SqliteMigrator.cs` | Embedded forward-only scripts, a transaction per script, SHA-256 checksums, and refusal of newer or edited histories | An edited migration or a database from a newer build is unsafe to guess about, so startup stops. Line endings are normalised so checksums match on Windows and Linux. |
| `SqliteConnectionFactory.cs` | Foreign keys on, 5 s busy timeout, `synchronous = FULL` | Spec 12: "completed records survive unexpected termination". FULL trades a little write speed for that guarantee. |
| `SqliteUnitOfWork.cs` | One connection with `BEGIN IMMEDIATE` | Taking the write lock up front avoids failing halfway through with a lock-upgrade error. |
| `SqliteDatabaseMaintenance.cs` | Integrity check before migrating, automatic pre-migration backup, WAL mode, online backup with verification, restore that checks the backup first and keeps a pre-restore copy | 15.3 "database migration backup"; 8.1 WAL; the backup/restore deliverable. Restoring never leaves you worse off than before. |
| `SqliteValues.cs`, `SqliteErrors.cs`, `SqliteCommandExtensions.cs` | One timestamp format (sortable UTC text), GUID text ids, enum names; error translation; parameter helpers | 8.1 "UTC timestamps stored in a consistent representation". The single place where CA2100 is suppressed, with a reason. |
| `Persistence/Repositories/*.cs` | Users, vehicles, missions (waypoints replaced as a set), flight sessions, audit (append and range query) | Phase 2 repository deliverable. Immutable fields (username, session start, source) are never written by updates. |
| `FileStorage/AppDataPaths.cs` | Data root with `Data`, `Logs`, `Backups`, `Flights`, `Maps`, `Media`; refuses paths that escape the root | 15.1 layout and SEC-005. This is a second check after settings validation. |
| `Logging/TrigunLogging.cs` | Serilog to daily CLEF JSON files with UTC timestamps, size cap and retention | APP-004 and section 16: structured logs with UTC time. JSON lines can be machine-read by a future diagnostics bundle. |

**Desktop** (`src/TrigunAeroOS.Desktop`)

| File | What | Why |
|---|---|---|
| `Composition/HostFactory.cs` | Validates settings before touching disk, creates folders, configures Serilog, registers persistence | A bad setting must not create folders in the wrong place. |
| `App.xaml.cs` | Prepares the database and runs the recovery scan on a background thread before showing the shell; shows a safe error and exits on database failure | Blueprint 12: no blocking I/O on the UI thread. |

**Tests** (141 in total, up from 43)

| Project | Covers |
|---|---|
| `Domain.Tests` (new, 42) | Coordinates, usernames, mission ordering, archive and duplicate, waypoint altitude rules, session transitions, audit code format |
| `Infrastructure.Tests` (+42) | Migrations (idempotent, tampered, newer, corrupt file untouched); CRUD; case-insensitive unique usernames; foreign keys; rollback; atomic mission plus audit; **restart preserves data**; raw-SQL `CHECK` and trigger enforcement; corrupt row detection; paging; **backup then restore**; garbage and foreign backups refused; recovery scan; path confinement; log file format |
| `Application.Tests` (+13) | Database path confinement, log retention bounds, data directory, paging limits |
| `Architecture.Tests` (+1) | Serilog must not leak into Domain, Contracts or Application |

**Config and docs:** `appsettings*.json` and `.env.example` gained `DataDirectory`. I added `docs/DATABASE.md` with the schema, startup sequence and recovery behaviour (a Phase 2 acceptance item), plus ADR-0007 (data location, Proposed) and ADR-0008 (persistence design). ADR-0003, ADR-0006, README, ARCHITECTURE and LICENSES were updated.

### Verification

- Linux: Release build with 0 warnings; format check clean; 141 of 141 tests passed against real SQLite files.
- Windows CI, first run: 1 of 141 tests failed. `Corrupt_file_is_reported_and_left_untouched` could not read the damaged database file afterwards because the file was locked. **Root cause:** after the integrity check failed, the SQLite connection went back to the connection pool and kept the file open. Windows locks open files; Linux does not, which is why it passed locally. This was a real product issue, not just a test issue, because an operator restoring a damaged file would hit the same lock. **Fix:** `SqliteConnectionFactory.ReleasePooledConnections()`, called whenever `InitializeAsync` fails, so a refused database file is never held open. The test was not changed.
- Not verified: launching the WPF window on Windows.

### Deviations from the blueprint

- `waypoints` uses `(mission_id, sequence_number)` as its key, with typed altitude and speed instead of `metadata_json` (ADR-0008).
- There is no `password_hash` column yet; it comes in Phase 3.
- `vehicles.configuration_json` is deferred until vehicle families are known.
- I added a `Backups\` folder to the 15.1 layout.

### Open items

- ~~The owner's answer on data location and retention.~~ Decided on 2026-12-04: the owner chose the shared `%ProgramData%` folder with nothing deleted automatically, the option already implemented. ADR-0007 is now Accepted.
- ACLs on `%ProgramData%\TrigunAeroOS` are applied by the installer (Phase 9).
- There is no UI for backup and restore yet (UI is deferred).
- Next: Phase 3 (authentication and authorization), after the owner's go-ahead.

---

## Entry 3: Phase 3 (sign-in and permissions)

**Date:** 2026-12-04 · **PR:** [#1](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/pull/1) · **Asked for:** "next", relayed as "start Phase 3 (sign-in and permissions), keep updating CLAUDE_LOG.md, and pause for go-ahead after this phase"

### Approach

1. **Start from the threat model, not the feature list.** This is a desktop app on a shared Windows PC with a local database. A Windows administrator on that PC can already copy or replace the database, so the app cannot defend against them. What sign-in can do is keep ordinary Windows users to their own Trigun role, slow down password guessing, and leave a record of who did what. Every design choice below follows from that.
2. **One enforcement point.** Every protected operation calls `AuthorizationService.RequireAsync(permission)`. It re-reads the session, user and credential from the database each time instead of trusting what was loaded at sign-in. That costs one small query per action, and in return a role change, deactivation or password reset takes effect immediately. The UI only hides buttons; it never decides.
3. **No new decisions for the owner where a standard exists.** Password storage follows the OWASP Password Storage Cheat Sheet (Argon2id), password rules follow NIST SP 800-63B, and the lockout is the OWASP short-and-growing pattern. Two things cannot be settled by a standard, so they are labelled Proposed in ADR-0009 and asked about: the role matrix (the blueprint itself marks the roles as Proposed) and how a locked-out administrator recovers.
4. **Build on the recommended recovery option while the owner decides.** A decision card asked how recovery should work. I built the recommended option, a Windows-admin-only reset tool, as a separate project so it can be deleted cleanly if the owner chooses otherwise.
5. **Choose the hashing library on evidence.** .NET has no built-in Argon2. I compared the maintained NuGet options and picked Konscious.Security.Cryptography.Argon2: MIT licence, pure managed code (no native binary to ship or review), widely used. I then **tested it against the RFC 9106 Argon2id test vector** rather than trusting it. It is wrapped behind `IPasswordHasher` and `internal`, and an architecture test keeps it there, so it can be swapped later.

### Changes and justification

**Domain** (`src/TrigunAeroOS.Domain/Security`)

| File | What | Why |
|---|---|---|
| `Permission.cs` | 11 permissions: view/manage vehicles, view/edit/archive missions, view/record flight sessions, view audit log, manage users, backup, restore | IAM-002. Permissions name actions, so features ask "may I edit missions?" rather than "is this a Planner?". Roles can then change without touching feature code. There is **no vehicle-command permission**, and a test fails if one is added (guardrail, ADR-0006 item 4). |
| `RolePermissions.cs` | The role matrix as a frozen lookup; unknown roles get nothing | Deny by default. A frozen dictionary cannot be changed at runtime. |
| `PasswordPolicy.cs` | 12 to 128 characters, no composition rules, not the username | NIST SP 800-63B: length matters, forced symbols do not help and push people to predictable patterns. 128 is a generous cap that also bounds hashing cost. |
| `LockoutPolicy.cs` | The 5th failure locks for 1 minute, doubling to 15 minutes | Blueprint 11.2 "lockout after repeated failures". Short lockouts stop online guessing without letting someone lock out a real operator for hours. |
| `UserCredential.cs` | Hash, failed count, lock end, "must change password" | Kept apart from `User` so that code listing users never loads hashes (least privilege). The hash must look like an encoded hash (`$…`), so plain text cannot be stored by mistake. |
| `UserSession.cs` | Idle timeout (refreshed by activity), absolute expiry (not refreshable), lock, end with reason | IAM-006. Locking on idle keeps unsaved work but needs the password again. The absolute limit stops a session staying open forever on an unattended PC. |

**Application** (`src/TrigunAeroOS.Application`)

| File | What | Why |
|---|---|---|
| `Abstractions/Security/IPasswordHasher.cs` | `Hash`, `Verify` returning Match, Mismatch or MatchNeedsRehash | Keeps the crypto library out of the application layer. MatchNeedsRehash lets parameters be raised later and hashes upgrade quietly at the next sign-in. |
| `Abstractions/Security/IOperatingSystemAdministrator.cs` | "Is this process elevated?" | The recovery tool's gate, faked in tests. |
| `Abstractions/Persistence/Repositories.cs`, `IUnitOfWork.cs` | Credential and session repositories, user counts | Needed for first-run detection and the last-administrator rule. |
| `Settings/SecuritySettings.cs` + validator | Idle 15 min (1 to 240), absolute 12 h (1 to 24) | Sites may need different values, but configuration must not be able to switch timeouts off (blueprint 10.3). Hash parameters and lockout are **not** configurable for the same reason. |
| `Security/AuthorizationService.cs` | The deny-by-default check described above; audits refusals | Blueprint acceptance: "unauthorized actions are denied". Idle timeout **locks** here too, the same as the shell timer, so the result does not depend on which notices first. (I found and fixed this inconsistency while writing the tests: the first version ended the session instead.) |
| `Security/AuthenticationService.cs` | Sign in, sign out, lock, unlock, change own password, session check, activity, close sessions on exit and after a crash | Unknown usernames spend the same hashing time and get the same answer as a wrong password, so the sign-in screen does not reveal which accounts exist. The right password is refused while locked out, otherwise lockout would not slow guessing. |
| `Security/FirstRunSetupService.cs` | Creates the first administrator only when there are no users | IAM-007: no default password. The "no users" check runs inside the write transaction, so two simultaneous setups cannot both succeed (tested). |
| `Users/UserAdministrationService.cs` | List, create (temporary password), change role, deactivate, reactivate, reset password | IAM-003..005. Administrators cannot deactivate or demote themselves, and the last active administrator cannot be removed, so the system can never end up with nobody able to manage it. Deactivation ends the user's sessions at once. |
| `Security/AdministratorRecoveryService.cs` | Resets an administrator's password only in an elevated Windows process; audited with Windows user and machine | ADR-0009 recovery. Adds no power that an elevated user lacks already. |
| `Audit/AuditQueryService.cs`, `Maintenance/DatabaseAdministrationService.cs` | Audit reading and backup/restore behind permissions | Show the pattern later phases follow. A restore ends all sessions, because the restored accounts may differ. |
| `Security/SecurityEventTypes.cs`, `AuditDetails.cs` | Fixed event names; details serialised as JSON | Consistent audit records that can be filtered. Details never include passwords or hashes. |

**Infrastructure** (`src/TrigunAeroOS.Infrastructure`)

| File | What | Why |
|---|---|---|
| `Security/Argon2idPasswordHasher.cs` | Argon2id t=3, m=64 MiB, p=2, 16-byte salt, 32-byte tag, PHC string, constant-time compare | OWASP's Argon2id guidance gives several equivalent settings; 64 MiB with t=3 takes about a quarter of a second here, which users do not notice but makes offline cracking expensive. When reading a stored hash, parameters above sane limits are refused **before** hashing, so a tampered database row cannot make sign-in allocate gigabytes. |
| `Security/WindowsOperatingSystemAdministrator.cs` | Checks membership of the built-in Administrators role in the current (elevated) token | Returns false on non-Windows, so the recovery tool fails closed. |
| `Persistence/Migrations/0002_identity.sql` | `user_credentials` and `user_sessions`, STRICT with CHECK constraints | The database refuses a plain-text "hash", a negative failure count, an end time without an end reason, or an expiry before the start, even from raw SQL (tested). A partial index makes the "open sessions" lookup cheap. |
| `Persistence/Repositories/SqliteUserCredentialRepository.cs`, `SqliteUserSessionRepository.cs`, `SqliteUserRepository.cs` | Storage for the above, plus user counts | Same conventions as Phase 2. Fields fixed at session start are never rewritten by updates. |
| `InfrastructureServiceCollectionExtensions.cs` | Registers the hasher and the elevation check | Composition stays in one place. |

**Desktop** (`src/TrigunAeroOS.Desktop`)

| File | What | Why |
|---|---|---|
| `ViewModels/ShellViewModel.cs` | Shows one page at a time and picks the first page (setup or sign-in) | Minimal shell only. The UI/UX specification is still pending, so these are plain labelled fields with no styling. |
| `ViewModels/Pages/*.cs` | First-run, sign-in, change-password, lock, home and user-admin pages | The phase needs a way to enrol users and sign in. The home page lists what the role allows, which helps testers see the matrix. Expected errors become one message line; an ended session sends the user back to sign-in. |
| `Behaviors/PasswordBoxAssistant.cs` | Copies a PasswordBox's text into the view model | WPF does not allow binding to a password box on purpose. This keeps MVVM without code-behind, and view models clear the value after each attempt. |
| `Views/ShellWindow.xaml(.cs)` | One template per page; a 30-second session timer; key and mouse input reported as activity | The timer applies idle lock and absolute expiry. Activity is written at most every 30 seconds, not on every key press. |
| `App.xaml.cs` | Closes sessions left by a crash at startup; ends the session on exit | APP-006: a sign-in never survives a restart. |

**AdminTool** (`src/TrigunAeroOS.AdminTool`, new): a console tool, `reset-admin-password <username>`. The password is read at a hidden prompt so it never lands in shell history or the process list. It uses the same configuration and data folder as the app.

**Tests** (235 in total, up from 141)

| Project | Covers |
|---|---|
| `Domain.Tests` (+40) | The **whole role matrix written out by hand**, one row per permission, and a check that the table covers every permission; password policy; lockout timing; credential and session rules |
| `Infrastructure.Tests` (+47) | **RFC 9106 test vector**; salts differ; wrong and tampered hashes fail; malformed or abusive hashes refused; rehash detection; credential and session storage; schema refuses bad rows; and end-to-end flows over a real database: first run (including two at once), sign in and out, unknown user looks like a wrong password, lockout and expiry, forced password change, refusals for four role and permission pairs (audited), role change applies immediately, idle lock and unlock, absolute timeout, deactivation ends sessions, administrators cannot remove themselves, duplicate usernames, crash leftovers closed, recovery needs elevation, audit history, and **no password in any audit row or stored hash** |
| `Application.Tests` (+5) | Timeout bounds |
| `Architecture.Tests` (+2) | Argon2 library must not leak out of Infrastructure; the hasher stays internal behind its interface |

**Docs:** ADR-0009 (new, Proposed). ADR-0006 item 9 now points to it. DATABASE.md describes schema version 2. LICENSES.md lists Konscious Argon2 and Blake2 (both MIT, checked in the package metadata). README and ARCHITECTURE describe sign-in and recovery.

### Verification

- Linux: Release build of all 10 projects with 0 warnings and 0 errors; `dotnet format --severity warn --verify-no-changes` clean; 235 of 235 tests passed.
- Windows CI: see the PR checks.
- Not verified: the WPF pages and the elevated recovery tool have not been run on a real Windows desktop here. The logic behind them is covered by the service tests.

### Deviations from the blueprint

- Blueprint 8.2 lists `users.password_hash`. I put it in a separate `user_credentials` table so profile reads never load hashes.
- The Analyst role has the same permissions as Viewer until analysis features exist.
- Windows single sign-on and multi-factor authentication are not included; neither is required by the blueprint.

### Open items

- The owner to confirm the role matrix and the recovery method (ADR-0009, decision card in the project thread).
- Next: Phase 4 (core functionality), after the owner's go-ahead.

---

## Entry 4: Open-source readiness

**Date:** 2026-12-04 · **Asked for:** "I want to make it open source"

### Approach

Making a repository public cannot be undone in practice (copies spread at once), and the licence decides what others may do with the code. So I reviewed what would be published, recommended a licence, and asked the owner to choose. No LICENSE file is added until they do, and making the repository public stays the owner's own step in GitHub settings.

### What I checked

- **Secrets and personal data:** none in the repository or its history. `.env` is ignored and only `.env.example` (no real values) is committed. Commits are authored with a no-reply address.
- **Third-party material:** every dependency is MIT or Apache-2.0 (LICENSES.md), and all are compatible with any of the licences offered.
- **Blueprint:** the specification document lives in the project files, not the repository, and discusses another vendor's product in detail. It should stay out of the public repository. The repository only names that product in the "independently designed, nothing copied" guardrails.
- **Export control:** UAV ground-control software can fall under export-control rules in some countries. I suggested the owner check this before publishing. I cannot give legal advice on it.

### Recommendation

Apache-2.0: permissive like MIT, but with an explicit patent licence and a clear contribution clause, which suits a project that may attract companies. MIT, GPL-3.0 and MPL-2.0 were offered as alternatives.

### Rules for future dependencies

Keep everything compatible with a permissive licence: FFmpeg only as an LGPL build loaded as separate DLLs (a GPL build would force GPL on the whole program); GDAL native drivers need a per-build licence check; avoid GPL-only packages.

### Open items

- The owner's licence choice. Then: add `LICENSE`, update LICENSES.md and ADR-0006 item 10, and add a short CONTRIBUTING note.
