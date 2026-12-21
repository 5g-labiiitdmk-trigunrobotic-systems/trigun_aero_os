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

---

## Entry 5: Phase 4 (core functionality)

**Date:** 2026-12-05 · **PR:** see the Phase 4 pull request · **Asked for:** "next", relayed as the go-ahead for Phase 4, on a fresh branch from the updated main with a new PR

### Approach

1. **Work around the open decisions, not through them.** The blueprint's Phase 4 needs a protocol parser, vehicle profiles and GIS import, but the owner has not chosen vehicles, protocols, GIS formats or mission formats (ADR-0006). Guessing one (for example writing a MAVLink parser) would lock in a product decision and could not be tested against real equipment. So I built every boundary for real and fed it with a small protocol this project defines and documents itself, **trigun-sim/1**, used only by the simulator and replay files. A real protocol later is one new decoder plus fixtures; nothing above the boundary changes.
2. **Make "no command path" structural.** The transport interface has open, read and dispose only. An architecture test fails if anything that writes or sends is added, so the guardrail does not depend on reviewers noticing.
3. **Test the parser against something it did not write.** Fixtures are produced by a separate Python encoder. If the C# decoder and the Python encoder disagree on byte order, scaling or the checksum, the fixture tests fail. The decoder is also fed random bytes and byte-at-a-time input to prove it never throws and always makes progress.
4. **Never invent limits.** Vehicle limits are all optional, have no defaults, and each needs a source document. Validation that cannot run because nothing is documented says so as a warning instead of passing silently. The policy layer always warns that no operational policy is configured.
5. **Derive "ready" instead of storing it.** Storing a "Ready" flag invites it to go stale after an edit. Readiness is computed from the latest stored validation, which must match a fingerprint of the current waypoints, vehicle and limits, and the current rule-set version.
6. **GeoJSON only, refuse the rest clearly.** GeoJSON needs no native code, so it fits the dependency policy. GeoTIFF, Shapefile and GeoPackage are recognised by their first bytes and refused with a message saying why (a GDAL build needs a licence review first).

### Changes and justification

**Domain**

| File | What | Why |
|---|---|---|
| `Vehicles/VehicleLimits.cs`, `VehicleProfile.cs` | Optional documented limits with a required source | MIS-005 checks against the vehicle profile; blueprint 7.4 forbids invented limits |
| `Telemetry/TelemetrySample.cs`, `TelemetryField.cs`, `TelemetrySampleValidator.cs` | Normalised sample in application units; `null` for missing; per-field range checks; timestamp checks | TEL-002, TEL-003, TEL-007. One bad field does not throw away the rest of the message. Ranges are physical, not operational |
| `Connections/ConnectionState.cs` | State machine with a transition table, backoff with full jitter | TEL-004 and blueprint 7.2: explicit states and bounded, spread-out retries |
| `Missions/Validation/*` | Layered validator, issues with codes and waypoint index, SHA-256 fingerprint | Blueprint 7.4 layers; MIS-004, MIS-007, MIS-008 |
| `Maps/MapLayer.cs` | Imported layer metadata and bounds | GIS-004, GIS-006 |
| `Security/Permission.cs`, `RolePermissions.cs` | `ConnectTelemetrySources`, `ViewMapLayers`, `ManageMapLayers` | Every new use case goes through the deny-by-default check |

**Contracts:** `Missions/MissionDocumentV1.cs`, the file schema, so the format is a public contract separate from the domain model.

**Application**

| File | What | Why |
|---|---|---|
| `Abstractions/Telemetry/ITelemetryTransport.cs` | Receive-only transport, decoder boundary, channel factory, decode problems | VEH-002: transport separate from protocol |
| `Telemetry/TelemetryConnectionManager.cs` | Connect and disconnect (permission-checked and audited), read loop with timeouts, sequence-gap and duplicate detection, bounded subscriber queues that drop oldest | Blueprint 7.1 pipeline, 7.2 connection handling, 12 bounded queues. An unexpected exception in a transport or decoder ends in Faulted rather than leaving the link looking alive (found by a test, see below) |
| `Telemetry/TelemetryState.cs`, `TelemetryDiagnostics.cs` | Latest value per field with Valid, Stale, Invalid or Unknown; counters for every kind of problem | Blueprint 7.3 and TEL-005. Ages use the monotonic clock so a clock change cannot make old data look new |
| `Missions/MissionService.cs`, `MissionFileFormat.cs` | Create, edit, validate, readiness, export, strict import | MIS-001 to MIS-008. Import refuses unknown properties so foreign or misspelt fields are never silently dropped |
| `Vehicles/VehicleService.cs`, `Maps/MapLayerService.cs` | Vehicle profiles with limits; map inspect and import, with refusals audited | VEH-001, GIS-003, GIS-007 |
| `Settings/TelemetrySettings.cs`, `AppSettingsValidator.cs` | Allowed transports (simulator and replay only), staleness, timeouts, retry count, queue size, GIS size and feature limits | Provisional defaults, labelled in ADR-0010 and range-checked at startup |

**Infrastructure**

| File | What | Why |
|---|---|---|
| `Telemetry/TrigunSim/*` | trigun-sim/1 framing, CRC-16, decoder with resync | The parser boundary with a protocol we can document and test fully |
| `Telemetry/Transports/SimulatorTransport.cs` | Simulated vehicle flying a circle, with a fault-injection mode | No hardware for tests. Faults rotate through noise, oversized frame, bad checksum, unknown type, out-of-range value, missing values, old timestamp, sequence gap and short payload |
| `Telemetry/Transports/ReplayFileTransport.cs`, `TelemetryChannelFactory.cs` | Replay of `.tsim` files, confined to the Flights folder by plain file name, 512 MB cap | VEH-006; blueprint 11.2 says replay must never command and untrusted paths must be confined |
| `Gis/GeoJsonFileInspector.cs`, `MapFileStore.cs` | Size check before reading, format sniffing, JSON depth limit, CRS check, coordinate ranges, `IsValidOp` geometry check; copy into Maps under a generated name and re-check the hash | Blueprint 11.2 treats imported files as untrusted |
| `Persistence/Migrations/0003_core_data.sql` and repositories | Vehicle limit columns, `mission_validations`, `map_layers`, all STRICT with CHECK constraints | Same conventions as Phase 2. The database itself refuses a "valid" row that has errors |

**Packages:** NetTopologySuite 2.6.0 and NetTopologySuite.IO.GeoJSON4STJ 4.0.0 (BSD-3-Clause, managed only). Microsoft.Extensions.TimeProvider.Testing 10.11.1 (MIT, tests only). Licences checked in the package metadata and listed in LICENSES.md.

**Tests** (378 in total, up from 235)

| Area | Covers |
|---|---|
| Parser fixtures (34) | 15 fixtures from the independent encoder, whole and byte-at-a-time; random input never throws; missing values stay null |
| Telemetry end to end (21) | Simulator fresh then stale; every injected fault counted while good data keeps flowing; out-of-range field marked Invalid; port that fails to open retried then Faulted; link drop and reconnect; silence gives Degraded then Faulted; slow subscriber loses oldest samples (counted); replay plays every frame; replay paths outside Flights refused; disallowed transport refused; Viewer and Planner cannot connect; throwing transport ends in Faulted |
| Telemetry state (6) | Unknown before data; per-field staleness; invalid hides value; wall-clock jumps do not change freshness; reset |
| Missions (21) | Limits saved and reloaded; ready only after a passing validation; edits, limit changes, archive and rule changes withdraw readiness; export/import round trip; 10 kinds of bad file refused with nothing stored; Viewer can read but not edit; database refuses inconsistent rows |
| GIS (16) | Valid file imported, copied and listed; bow-tie polygon, projected CRS, metre coordinates, broken JSON, non-GeoJSON, empty, malformed ring and wrong extension refused and audited; GeoTIFF, Shapefile and GeoPackage recognised; size limit; missing file reported; null geometry is a warning; only Planner and Administrator can import |
| Domain | Vehicle limits rules; every validator layer; sample validator; connection state reachability and jitter bounds |
| Settings and architecture | New settings range-checked; only Simulator and Replay allowed; transport is receive-only; NetTopologySuite stays out of the core layers |

**Docs:** ADR-0010 (new, Proposed). `docs/formats/trigun-sim-v1.md` and `docs/formats/mission-v1.md` (new). `docs/COMPATIBILITY.md` (new, VEH-007). ADR-0009 matrix gains the new permissions. ADR-0006 rows 2, 3, 5 and 6 updated. DATABASE.md describes schema version 3. LICENSES.md, README, ARCHITECTURE and `config/appsettings.json` updated.

### Bugs found while testing

- **A transport that threw an unexpected exception left the connection showing Connected forever.** The read loop only handled I/O errors and cancellation. It now ends in Faulted with a logged error, and a test uses a deliberately broken transport to prove it.
- **The simulator's "short payload" fault crashed the simulator itself** instead of sending a short frame. Fixed, which is how the bug above was found.
- **A Phase 3 test was flaky** (about one run in six). `Tampered_hash_does_not_match` changed the last base64 character of the hash, which for a 32-byte tag can change only padding bits, so the "tampered" hash sometimes decoded to the same bytes. The test now changes a character inside the tag. The hasher itself was correct.
- **Settings accepted numeric field names** such as `"99"` in the per-field staleness map, because enum parsing accepts numbers. It now accepts only the field names.

### Verification

- Linux: Release build of all projects with 0 warnings and 0 errors; `dotnet format --severity warn --verify-no-changes` clean; 378 of 378 tests passed, and the infrastructure suite passed 8 runs in a row after the flaky test was fixed.
- Windows CI: see the PR checks.
- Not verified: nothing in Phase 4 has a UI yet (that is Phase 6), so it has only been exercised through tests.

### Deviations from the blueprint

- Phase 4 lists "protocol parser" as if a protocol were known. None is chosen, so the parser is for the project's own documented test format. Real protocols wait for the owner (ADR-0006 items 2 and 3).
- "Basic GIS import" covers GeoJSON only. Other blueprint formats need GDAL, which needs a licence review first.
- Replay plays as fast as it reads; timed playback is part of Phase 5's replay work.

### Open items

- Owner to confirm ADR-0010: the mission file format, the provisional telemetry and GIS defaults, and the new permissions.
- Still open from before: the role matrix and recovery method (ADR-0009), and the licence choice (Entry 4).
- Next: Phase 5 (advanced functionality), after the owner's go-ahead.

---

## Entry 6: Phase 5 (advanced functionality)

**Date:** 2026-12-10 · **PR:** see the Phase 5 pull request · **Asked for:** "merge and next", then "go on wd the project", relayed as: merge the Phase 4 PR, then build the next phase on a fresh branch with a new PR

### Approach

1. **Merge first, then branch from the result.** PR #2 (Phase 4) was merged as asked, and the branch was restarted from the new `main` so Phase 5 is reviewed on its own.
2. **Build to the acceptance criteria.** Blueprint section 19 accepts Phase 5 when interrupted-recording recovery tests pass, export round trips pass, and replay cannot issue commands. Each of these has direct tests: recovery with fault injection (full disk, busy database, slow disk, crash part-way through a batch), exports read back and compared record by record with the database, and an architecture test proving replay has no path to a transport.
3. **Make every failure visible and counted.** The blueprint says never drop data silently (section 12). The recorder counts every sample it could not keep and marks the session as having gaps. A full disk stops the recording with a reason instead of retrying forever. Recovery checks the records against the last checkpoint and says `Recovered` or `Corrupt`, never just "fine".
4. **Let the database refuse bad data too.** Recorded values are stored in typed columns with range checks, so a bug upstream cannot store a latitude of 95. This is a deliberate change from the JSON payload sketched in blueprint 8.2 (see Deviations).
5. **Keep open decisions open.** No real protocol, video source or codec has been chosen. Exports use formats this project defines and documents, video uses a test pattern, and new limits are labelled provisional in ADR-0011.
6. **Use tests to find real bugs, not to confirm the design.** The slow-disk test found a lock-starvation bug (see below), which changed the recorder's design.

### Changes and justification

**Domain**

| File | What | Why |
|---|---|---|
| `FlightSessions/FlightSession.cs` | Record and drop counts, end reason, `HasGaps`; `Checkpoint` (only while recording, counts never go down); `MarkRecovered(count)` refuses fewer records than the checkpoint | LOG-003, LOG-004. Recovery must not claim more than it can prove |
| `FlightSessions/FlightRecord.cs` | Record, summary and history query types; the query refuses a date range that ends before it starts | LOG-002, LOG-005; bad filters never reach SQL |
| `Geofences/Geofence.cs` | Inclusion and exclusion polygons; ring checks (closed, 3+ distinct corners, at most 180° of longitude, 10,000 points, 100 holes); every edit bumps the version | GEO-001, GEO-005. The antimeridian is refused with a clear message instead of being drawn the wrong way round the globe |
| `Media/MediaFile.cs` | Media metadata; paths must stay inside the Media folder | Blueprint 11.2: untrusted paths are confined |
| `Telemetry/TelemetrySample.cs` | `RejectedFields` and `WithoutFields` | Invalid values are removed before anything stores or forwards them |
| `Missions/Validation/*` | Fingerprint includes each geofence's id and version; rule set `trigun-mission-rules/2` | Editing a geofence must withdraw readiness |
| `Security/*` | `ExportFlightData`, `ConnectVideoSources`, `ViewDiagnostics` | Deny by default for every new use case |

**Application**

| File | What | Why |
|---|---|---|
| `FlightLogs/FlightRecorder.cs` | Own bounded queue, batched writes that checkpoint, busy retries, full-disk stop, bounded stop flush, fair lock sharing | LOG-001 to LOG-003, blueprint 12. Never blocks the receive loop |
| `FlightLogs/FlightSessionRecoveryService.cs` | After marking sessions `Interrupted`, checks their records and marks them `Recovered` or `Corrupt`, audited | LOG-004 |
| `FlightLogs/FlightHistoryService.cs` | Search, summary, paged records, media attach | LOG-005 (summaries), LOG-007 (history) |
| `FlightLogs/FlightExportService.cs`, `FlightFileFormat.cs` | CSV and native exports with SHA-256 sidecars; verification | LOG-006, LOG-008. The hash is taken from the file on disk, not from memory |
| `Replay/SessionReplay.cs` | Ordered, paced, pausable replay on its own clock; frames marked as replay | Blueprint 7.7; replay must never command |
| `Missions/GeofenceService.cs`, `GeofenceChecks.cs` | Geofence CRUD with refusals audited; mission checks for waypoints and legs, each with a planning-only disclaimer | GEO-002 to GEO-004 |
| `Video/VideoStreamMonitor.cs` | Receive-only stream with bounded frames, health, stall detection and reconnects; recording refused | VID-001 to VID-005 |
| `Diagnostics/DiagnosticsService.cs` | One snapshot with plain warnings | Blueprint 12 observability |
| `Audit/AuditQueryService.cs` | Filtered search | The blueprint's AuditService: "append and query authorised audit events" |
| `Telemetry/TelemetryConnectionManager.cs` | Per-subscriber queue size and drop count; publishes the sample without invalid fields | So the recorder never stores a value that failed validation |
| `Settings/*` | Recording, Video and Diagnostics sections, range-checked at startup | Provisional defaults listed in ADR-0011 |

**Infrastructure**

| File | What | Why |
|---|---|---|
| `Persistence/Migrations/0004_flight_data.sql` | `telemetry_records`, `geofences`, `media_files`, new session columns, audit index | All STRICT with CHECKs, same conventions as earlier phases |
| `Persistence/Repositories/*` | Record, geofence and media repositories; session search; audit search matched with `substr` | Constant SQL only. `LIKE` would treat `%` and `_` in a filter as wildcards |
| `Persistence/Sqlite/SqliteErrors.cs` | `SQLITE_FULL` maps to `StorageFull` | So the recorder can tell a full disk from other failures |
| `FileStorage/ManagedFileStore.cs` | Confined paths (backslashes treated as separators on every OS), links refused, write to a temp file then move without overwriting | Exports never replace an existing file and are never half-written |
| `FileStorage/StorageHealthProbe.cs` | Free and total space, database size | Low-disk warning |
| `Gis/NtsGeometryService.cs` | Polygon validity with readable reasons, point location, leg checks | Uses the NetTopologySuite already approved in Phase 4 |
| `Video/TestPatternVideoProvider.cs` | 64×48 test pattern with fault injection | No hardware or codec needed for tests |

**Packages:** none added.

**Tests** (474 in total, up from 378)

| Area | Covers |
|---|---|
| Recorder (12) | Contiguous indexes and audit; rejected fields stored as null; one recording at a time; unknown vehicle and Viewer refused; slow disk counts overflow and keeps receiving; full disk keeps 30 records and marks `storage_full`; busy database retried without loss; real `SQLITE_FULL` maps to StorageFull; crash recovered past the checkpoint; gaps and short counts marked `Corrupt`; the database refuses impossible values |
| Export and history (18) | CSV and native round trips equal the stored records (2,346 records, across export pages); checksum verified, then tampering, malformed and missing sidecars detected; paths outside Exports refused; no overwrite; formula escaping; recording sessions refused; Analyst may export, Viewer may not; audit; SQL summaries; search filters and paging; media confinement in the service and in the database; audit search with literal wildcards |
| Replay (9) | Sender-time order with index tie-break; long gaps shortened; pause and resume; speed limits; freshness in recorded time; permission and audit |
| Geofences (13) | Inside, outside, edge and hole; leg checks; bow-tie and stray hole refused with reasons; open, degenerate and antimeridian rings refused; save and reload; version bumps; mission errors for inside, crossing and outside-inclusion; a geofence edit withdraws readiness; Viewer cannot edit |
| Video and diagnostics (9) | Streaming with frame rate and age; decode errors and drops counted; stall then reconnect; Faulted after the retry budget; reconnect after a drop; provider allow-list and permissions; recording refused; diagnostics warnings; real storage probe |
| Domain, settings, architecture | Checkpoint and recovery rules; `WithoutFields`; geofence and media path rules; new settings ranges; replay has no transport path; video interfaces are receive-only |

**Docs:** ADR-0011 (new, Proposed). `docs/formats/trigun-flight-v1.md` and `docs/formats/flight-csv-v1.md` (new). DATABASE.md describes schema version 4 and the new recovery outcomes. COMPATIBILITY.md lists exports and video sources. The ADR-0009 matrix gains the new permissions. ADR-0006 row 7, README, ARCHITECTURE, the ADR index and `config/appsettings.json` updated.

### Bugs found while testing

- **A slow disk could lock everyone else out of the database.** With a backlog, the recorder took the write lock again as soon as it committed. SQLite's busy wait sleeps between tries, so other connections almost never got in, and the stop request itself timed out after 30 s. The writer now pauses after each batch for as long as that batch took, which keeps it to about half of the lock time. The slow-disk test passes repeatedly.
- **Paths with `..\` were not refused on Linux,** because `\` is an ordinary character in Linux file names. The file store now treats `\` as a separator on every OS, so tests on Linux check the same thing Windows enforces.
- **The busy-retry test failed on Windows CI** (14 samples dropped). It recorded the 500 Hz test simulator with batches of 10, and each commit waits for the disk to confirm the write. The Windows runner's disk is much slower (the infrastructure suite takes 59 s there against 4 s on Linux), so the queue overflowed during the retry backoff and the drops were correctly counted. The product behaved as designed. The test now uses 50 Hz telemetry so it checks only that retries lose nothing.
- **A test helper used `PRAGMA max_page_count` on a temporary table,** which limits only the main database, so no error was raised. The test now fills a main-database table. This was a test bug, not a product bug.

### Verification

- Linux: Release build of all projects with 0 warnings and 0 errors; `dotnet format --severity warn --verify-no-changes` clean; 474 of 474 tests passed, and the infrastructure suite passed 8 more runs in a row.
- Windows CI: see the PR checks.
- Not verified: there is still no UI for these features (Phase 6), and video has only been tested with the test pattern.

### Deviations from the blueprint

- **Typed columns instead of `payload_json`** for telemetry records (blueprint 8.2). The reasons are database range checks and SQL summaries. The cost is a migration when a protocol adds a field.
- **Exports go to `Flights\Exports`** inside the managed data folder, not to a folder the user picks. A "save as" copy belongs with the UI in Phase 6.
- **Video has no codec.** Real sources and recording need an owner decision (ADR-0006 item 7) and a licence review.
- **Replay reads from the database,** not from export files. Importing an export back into the database is not built yet.

### Open items

- Owner to confirm ADR-0011: the export formats, provisional limits and new permissions.
- Still open from before: ADR-0010 formats and defaults, the ADR-0009 role matrix and recovery method, and the licence choice (Entry 4).
- Next: Phase 6 (frontend implementation), after the owner's go-ahead.

## Entry 7: Phase 6 (screens from the owner's mockup)

**Date:** 2026-12-10 · **PR:** see the Phase 6 pull request · **Asked for:** the Mission Control mockup with "this is the interface there would be no password or licence part as of now"; "Make them work" for the flight-control buttons (on the condition that a safety specification and a chosen protocol come first); then "okay 2 nd three", relayed as: start Phase 6 (build the screens now, the control buttons after the safety spec) and accept the five roles with the app opening as admin

### Approach

1. **Use the mockup as the layout, and keep its spirit on the other screens.** Mission Control follows the mockup card by card. The eight other menu entries were not drawn, so they reuse the same cards, colours and spacing for the features built in Phases 3 to 5.
2. **No sign-in screen, without throwing away Phase 3.** "No password" was read as "open the app without asking for one", not "remove accounts". The app signs in automatically as a local administrator in a real, audited session, so permissions and the audit trail still work. One setting brings the password screens back.
3. **Show the flight controls, but make them do nothing yet.** The owner chose to make them work, on the condition that a safety specification and a protocol come first. No autopilot has been named, so the buttons are drawn disabled with a plain explanation, and a test keeps it that way until the specification is approved.
4. **Never show made-up numbers.** The mockup shows ETA, progress, flight mode, wind and humidity. The test protocol does not send them and there is no weather source, so the screen says so instead of inventing values. Missing values are dashes, never zero.
5. **Keep screens away from the disk and hardware.** View models use Application services only, live values are copied from memory twice a second, and slower work is asynchronous. An architecture test enforces the boundary.
6. **Test what can break silently.** WPF only runs on Windows, and a misspelt resource name is a crash when a screen opens. A Windows test builds every page template, and a cross-platform test checks that every resource a screen names exists.

### Changes and why

**Application**

| File | What | Why |
|---|---|---|
| `Settings/SecuritySettings.cs`, `AppSettingsValidator.cs` | `SignInMode` (`Automatic` by default, or `Password`), validated | Owner: no password for now; reversible by one setting |
| `Security/AuthenticationService.cs` | `SignInAutomaticallyAsync`: uses `local-admin` (created on an empty database with a random password nobody knows) or the oldest active administrator; a normal session with audit events marked `mode: automatic`; refused in `Password` mode | Keeps sessions, permissions and audit working without a sign-in screen |
| `Security/SecurityEventTypes.cs` | `setup.local_administrator_created` | The account creation is audited |

**Desktop**

| File | What | Why |
|---|---|---|
| `Views/ShellWindow.xaml(.cs)` | Header (overall, link, GPS, battery, warnings, user), side menu, status bar, page area; 500 ms live tick and the 30 s session check | Mockup layout; live values without blocking the UI thread |
| `Views/PageTemplates.xaml` | Templates for all nine pages | One place for layout; view models stay free of WPF layout |
| `Themes/Theme.xaml`, `Converters.cs` | Colours named by purpose, card, button, pill and menu styles; tone-to-colour converters | Mockup style, changeable in one place |
| `Controls/MapView.cs`, `LineChart.cs`, `ArcGauge.cs` | Vector map (geofences, route, waypoints, track, vehicle, scale bar), altitude chart, gauges, drawn in code | No basemap source is approved, and no third-party UI package was needed |
| `Presentation/*` | Display formatting, map projection, bounded on-screen history, status rules, mission facts | Pure functions, testable without a window |
| `ViewModels/ShellViewModel.cs`, `LiveStatusViewModel.cs`, `DesktopServices.cs` | Navigation, automatic sign-in, live status, diagnostics every 10 s | One owner for session and live state |
| `ViewModels/Pages/*` | Mission Control, Mission Planner, Flight Operations, Live Feed, Fleet, Data & Media, Analytics, Geofence, System Settings; `HomeViewModel` removed | Every Phase 3 to 5 feature reachable from the menu |
| `Composition/HostFactory.cs`, `App.xaml` | Registers `DesktopServices`; merges the theme | Wiring |
| `config/appsettings.json` | `"SignInMode": "Automatic"` | Makes the default visible |

**Packages:** none added.

**Tests** (496 in total, up from 474: 482 run everywhere, 14 only on Windows)

| Area | Covers |
|---|---|
| Automatic sign-in (4) | Empty database creates `local-admin` and signs in; repeated runs reuse it and end the previous session; existing accounts use the oldest administrator; refused in `Password` mode |
| Settings (1) | `SignInMode` default and invalid values |
| Desktop source (3, cross-platform) | No Infrastructure, SQLite or serial-port use outside `Composition/`; every `StaticResource` exists; flight-control buttons disabled and no command methods in view models |
| Presentation (13, Windows) | Dashes for missing values; hemispheres; durations and sizes; haversine distance; projection keeps points in view, north up, single point; bounded history skips gaps; link tones; overall status; geofence corner parsing and errors; waypoint row parsing |
| XAML smoke (1, Windows) | Theme loads and every page template builds |

**Docs:** ADR-0012 (new, Proposed); ADR-0009 note on sign-in; ARCHITECTURE, README, the ADR index and UI_UX_SPECIFICATION_TODO updated.

### Verification

- Linux: build of all projects with 0 warnings and 0 errors; `dotnet format --severity warn --verify-no-changes` clean; 482 of 482 tests passed.
- Windows CI: runs all 496, including the XAML smoke test. See the PR checks.
- Not verified: nobody has looked at the running window yet. The layout has only been compiled and smoke-tested, not seen on a screen.

### Deviations from the mockup

- **No satellite map.** Tiles need a source, licence and offline cache; the map is drawn as vectors with a notice.
- **No EO/IR switch.** Only the test pattern exists as a video source.
- **Progress, ETA, flight mode and weather say "not reported".** The test protocol sends none of them.
- **Control buttons are disabled** until the safety specification is approved.

### Open items

- Owner to name the autopilot (ArduPilot, PX4 or other) so the flight-command safety specification can be written.
- Owner to confirm ADR-0012 (automatic admin sign-in for everyone on the PC, vector map, display thresholds).
- Still open: ADR-0010 and ADR-0011 confirmations, ADR-0009 recovery method, and the licence (on hold by the owner's request).

## Entry 8: Phase 7 (testing and debugging)

**Date:** 2026-12-10 · **PR:** see the Phase 7 pull request · **Asked for:** "merge and move to next", relayed as: PR 4 was already merged, so this is the go-ahead for Phase 7; leave the flight-control buttons disabled because the autopilot is still unanswered

### Approach

1. **Measure before writing tests.** Line coverage across Domain, Application and Infrastructure was 89.6 %. The gaps that mattered were sign-in edge cases, user administration, backup and restore through the application, and the service wiring (0 %: no test ever built the real container). Tests went there first, not to lines that are easy to cover.
2. **Test the application as it is really put together.** New tests build every Application and Infrastructure service from real settings and a real data folder, then start, use, crash and restart it. The UI automation test goes further: it starts the desktop's own composition root and window, and drives every screen.
3. **Treat outside files as hostile.** Each reader got hand-written cases for its rules, plus 400 seeded random mutations of a valid file. Seeds are fixed so any failure reproduces.
4. **Run the simulator long and fast.** Ten times the production telemetry rate, with a display reader competing with the recorder, then the recording replayed. Lost samples, stalls and memory growth all fail the run.
5. **Fix what the tests find, and keep the test.** Each of the five defects has a test that fails without its fix (see `docs/testing/DEFECTS.md`).

### Defects fixed

| ID | Summary | Fix |
|---|---|---|
| D-1 (High) | A second copy of the app (for example another Windows user) treated the first copy's live recording and sign-in as crash leftovers and closed them | `DataFolderLock`: one running copy per data folder (ADR-0013); the admin tool also refuses while the app is open |
| D-2 | Replay at high speed silently skipped most frames (1,024 of 4,988) | Replay waits for its reader instead of dropping |
| D-3 | `async void` exit handler: the process could end before the recording was finished and the sign-in closed | `AppShutdown`, waited for (bounded) at exit |
| D-4 | Screens skipped loading the item they selected on opening (Analytics, Mission Control, Mission Planner, Geofence, Data & Media) | `RunWhenFreeAsync` runs follow-up work after the current work instead of dropping it |
| D-5 | Empty mission file reported with parser jargon | Checked before parsing |

### Changes and why

| File | What | Why |
|---|---|---|
| `Infrastructure/FileStorage/DataFolderLock.cs`, `Application/Abstractions/Files/ApplicationAlreadyRunningException.cs` | Exclusive lock on `Data\instance.lock`, released by the OS on exit or crash | D-1 |
| `Desktop/Composition/HostFactory.cs`, `App.xaml.cs`, `AdminTool/Program.cs` | Take the lock; plain message when another copy runs | D-1 |
| `Desktop/Composition/AppStartup.cs`, `AppShutdown.cs` | Start-up and shutdown steps in one place; exit waits for shutdown | D-3, and so the UI test starts the app exactly as users do |
| `Application/Replay/SessionReplay.cs` | Bounded queue now waits; `Dropped` removed (always zero now) | D-2 |
| `Desktop/ViewModels/Pages/PageViewModel.cs` and five pages | `RunWhenFreeAsync` for selection-driven loading | D-4 |
| `Application/Missions/MissionFileFormat.cs` | Empty-file check | D-5 |
| `Desktop.csproj` | `InternalsVisibleTo` the desktop tests | The UI test uses the internal composition root |
| `Directory.Build.props` | Version 0.7.0, informational 0.7.0-rc.1 | Release candidate (blueprint 19 deliverable) |
| `.github/workflows/ci.yml` | Publishes the app and admin tool with a `SHA256SUMS.txt` as the `TrigunAeroOS-release-candidate` artifact | Release candidate; unsigned, no installer until Phase 9 |
| `Directory.Packages.props`, infrastructure test project | `Microsoft.Extensions.DependencyInjection` (test only, already shipped with the app through Hosting) | The composition tests build the real container |

**Tests** (559 in total, up from 496: 544 run on every OS, 15 only on Windows)

| Area | Covers |
|---|---|
| Security edge cases (12) | Password reset ends sessions, clears lockout and forces a change; policy and permission on reset; resetting your own password; manual lock; lock/exit/unlock with no session; lockout from the lock screen; deactivated while locked; unlock after the absolute timeout; exit ends the session; same or wrong current password; demotion and idempotent changes; unknown users |
| Composed application (6) | Every registration builds; start-up creates the database and signs in automatically; crash while recording, second copy refused, restart recovers, export verifies; lock released on normal exit; backup and restore through the application; backup needs permission |
| Malformed input (39) | Mission files (13 broken cases, too many waypoints, 100,000-deep nesting, 400 mutations); native and CSV flight files (headers, order, counts, columns, numbers, 800 mutations); GeoJSON (11 broken cases, missing and oversized files, 400 mutations) |
| Damaged replay files (3) | Seeded byte damage through the real reader and pipeline: intact frames play, damage is counted, nothing out of range gets through |
| Simulator soak (2) | Sustained 10× rate with recording and a display reader, then full replay in order; sustained bad input |
| UI automation (1, Windows) | The real app through every screen, recording, export, close and restart; fails on any WPF binding error |

**Docs:** `docs/testing/TEST_REPORT.md` and `docs/testing/DEFECTS.md` (new); ADR-0013 (new, Accepted); README, ARCHITECTURE and the ADR index updated.

### Verification

- Linux: build of all projects with 0 warnings and 0 errors; format check clean; 544 of 544 tests passed; the soak test also passed a 300-second run (99,524 records, nothing lost, no memory growth).
- Windows CI: runs all 559, including the UI automation test, and publishes the release candidate. See the PR checks.
- The first Windows CI run failed three tests, all fixed:
  - **The data-folder lock was released only when the process ended, not when the host was disposed.** The container disposes only what it creates, and the lock had been registered as a ready-made instance. The UI automation test caught this when it restarted the app in the same process. The lock is now created through a factory and resolved once, so disposing the host releases it.
  - **A version test still expected 0.1.0.** It now reads the expected version from the assembly.
  - **The soak test's upper bound on displayed samples was too tight for the slower Windows runner.** The display also sees samples from just before recording starts and just after it stops.
- Not verified: how the screens look to a person, accessibility and scaling, file dialogs, and the Windows elevation check (known issues K-7 to K-9).

### Open items

- Owner to approve the known issues in `docs/testing/DEFECTS.md` (blueprint 19 acceptance for Phase 7).
- Owner to name the autopilot, for the flight-command safety specification.
- Still open: ADR-0009 to ADR-0012 confirmations; the licence is on hold at the owner's request.

## Entry 9: Layout fixes from the owner's screenshot review

**Task:** The owner reviewed the Phase 7 screenshots and flagged alignment problems on Mission Control and in the header, and asked to hide the version text in the header.

**Approach:** The CI screenshots show the window at about 1,080 pixels wide, close to the 1,100-pixel minimum, so every fix makes the screens fit at the minimum size rather than only at 1440 × 900. Only layout and wording changed. No behaviour changed.

| Change | Why |
|---|---|
| Header: removed the version text (still on System Settings) | Owner asked to hide it. The long build version pushed the status pills and user chip off the right edge |
| Header user chip shows only the display name, with name and role in the tooltip (new `ShellViewModel.UserName`) | "Local administrator · Administrator" was too wide and was cut off |
| Status bar shows "Production · .NET 10.0.16" | The runtime description already starts with ".NET", so ".NET .NET" was printed |
| Mission Control: column widths 1.45 / 1.35 / 1 with minimum widths; vehicle tiles in two columns; tile labels on one line with an ellipsis; "Distance (home)" renamed "From home"; values 15 pt with the full value in a tooltip | Three tiles per row were about 65 pixels wide, so labels broke mid-word ("Altitu de") and values were cut ("9.999") |
| Mission Control: vehicle title and telemetry badge in a grid | The badge took the space and cut "Vehicle" to "Vehicl" |
| Quick action labels wrap and centre | "Arm / Disarm" was cut off |
| Map: the "No basemap" note is cut with an ellipsis, and the map clips its own drawing | The note ran outside the map card on Mission Planner and Analytics |
| Mission Planner: column widths 220 / 1.4 / 1, minimum 90 pixels for Latitude and Longitude | The waypoint coordinates were cut to "10." and "9.9" |
| Analytics summary: space between the two fact columns | Values ran into the next column's dot ("136●") |
| Readiness messages say "Run the check again" / "Press Check again" | The button is called Check, not Validate. The "Not ready" seen on the planner screenshot is correct: the test adds a geofence after the check, and any change withdraws readiness |

### Verification

- Linux: build clean, format clean, Application, Architecture and Infrastructure tests pass.
- Windows CI runs the UI automation test, which fails on any WPF binding error, and prints new screenshots into the job log.

## Entry 10: Restyle every screen to the owner's new design

**Task:** The owner sent a Claude Design canvas (9 screens in dark and light, plus a WPF token sheet) and asked for the UI to be "exactly same". See ADR-0014.

**Approach:** The work is stacked on the Phase 7 branch (PR #5), because PR #5 holds the UI test that takes the review screenshots and had not been merged yet. Only the look and layout changed; every command, permission check and service call works as before. Where the design shows something the application cannot do yet, the element is drawn but disabled, or shows "—", with a tooltip saying why (asked on a decision card; this is the recommended option).

| Change | Why |
|---|---|
| `Themes/Palette.Dark.xaml` and `Palette.Light.xaml`, generated from the design's token sheet, same keys in both | The design defines two themes from one set of named colours |
| `ThemeManager` swaps the palette at run time; Settings has Dark / Light / Match Windows | The design asks for a theme switch in Settings |
| Every palette colour read with `DynamicResource`; tone colours via the `ToneAssist.Tone` attached property and style triggers instead of converters | A `StaticResource` or a converter keeps the old colour after a theme switch |
| `IUserPreferenceStore` (Application) and `UserPreferenceStore` (Infrastructure, JSON per Windows user under the data root) | The theme and rail choice must survive a restart; screens may not touch files (ADR-0002) |
| IBM Plex Sans and Mono embedded, OFL licence shipped and listed in `LICENSES.md` | The design's type; OFL is permissive, so it fits the open-source plan |
| `Themes/Icons.xaml` (55 line icons from the design) and `IconView` | The design's icon set, drawn the same way at every size and in both themes |
| `Theme.xaml` rewritten: text styles, panels, buttons (primary, danger, ghost, strip, unavailable), inputs, switch, segments, tables, scrollbars, rail items | The token sheet's components |
| Shell: 28 px status strip (link, GPS, battery, mode, armed, recording, alerts, user, UTC), 168 / 48 px collapsible rail, Settings at the foot of the rail | Design layout. MODE and ARMED show "—": the test protocol does not report them |
| Mission Control: full-height map with overlays (map modes, zoom, mission chip, no-vehicle card), control strip, right column with PFD, telemetry, video and messages | Map-first layout from the design |
| New `PrimaryFlightDisplay` and `Meter` controls; `MapView` and `LineChart` redrawn in the design's style; `ArcGauge` removed | Instrument-style telemetry from the design |
| Planner, Flight Operations, Live Feed, Fleet, Data & Media, Analytics, Geofence and Settings rebuilt on the toolbar + panel layout | Design layout for each screen |
| Planner check panel lists each issue as a PASS / WARN / FAIL line (`CheckLine`) | Design's check list, filled from the real validation result |
| Live status keeps the last 50 status changes as messages | The design's Messages panel, from real events only |
| Flight-control buttons stay disabled with the safety-specification tooltip (dashed "unavailable" style) | ADR-0012 decision 3 still applies |
| Tests: palettes have the same keys; no `StaticResource` for palette brushes; XAML smoke test builds every page in both themes; UI test captures every screen in dark (01–09) and light (10–18); preference store tests | Keep the two themes in step and catch missing resources before run time |

### Verification

- Linux: whole solution builds with 0 warnings and 0 errors; format check clean; Architecture, Domain, Application and Infrastructure tests pass.
- Windows CI runs the XAML smoke tests and the UI automation test (fails on any binding error) and prints the 18 screenshots into the job log.

### Open items

- Decided 2026-12-15: the owner chose "Exact look, real data only" for the design's features that do not exist yet (ADR-0014 decision 5).
- Owner to confirm ADR-0014; the autopilot choice for the safety specification is still open.

### Fixes after the first Windows screenshots

The CI window is about 1,084 × 750 logical pixels, smaller than the design's 1,440 × 900, so these fixes make the screens fit the 1,100-pixel minimum.

| Change | Why |
|---|---|
| Icon paths that start with a relative move (`m`) now start from (0,0) | Joining an icon's paths made the second path start where the first ended, which broke Analytics, Live Feed, Abort, chevrons and others |
| Combo boxes show the item name (`ItemTemplateSelector` in the template) | The mission and vehicle boxes showed the type name instead of `DisplayMemberPath` |
| The map numbers every waypoint from 1; "H" marks the first position seen on the connection, only on Mission Control | The first waypoint was drawn as home, so waypoint 5 seemed to be missing |
| Mission Control: layer buttons and mission chip side by side; control strip buttons share the width; video panel shrinks on short windows so Messages stays visible; "No vehicle" card centred | Elements overlapped or were cut off at the minimum size |
| PFD tape numbers stay clear of the "GS m/s" and "ALT m" captions; the altitude profile leaves room for point labels; the "No basemap" note moves above the scale bar on narrow maps | Text overlapped |
| Status strip cells 2 px narrower each side, user name capped at 120 px | The alert count was hidden at the minimum width |
| Second screenshot pass: the cursor readout moves to the top right of the map, so the control strip gets the full map width; the empty video panel keeps only the icon, title and button (details in the tooltip) so it fits a short window; "Centre on home" re-checks whether it can run when the map changes | The strip buttons were squeezed to icons, and "Centre on home" stayed disabled after live data arrived |

## Entry 11: Phase 8 (security and performance) and the flight-command safety specification

**Task:** Phase 8 of the blueprint: review the threat model, secrets and key storage; profile telemetry and GIS; test storage pressure; review dependencies; verify installer and update signatures. Deliverables are a security assessment, a performance report and a remediation record. The owner also answered the autopilot question with "all type of autopilots", which unblocks the flight-command safety specification. Writing that specification was the owner's condition before any flight-command code (2026-12-10).

**Approach:**
- Every threat in blueprint 11.1 and every control in 11.2 and 11.3 was checked against the code and its tests, rather than restated.
- The performance targets in blueprint 12 are measured by new tests on realistic volumes. Each test fails only on a clear miss, so that slow CI machines do not cause false failures.
- Storage pressure is tested on a genuinely full volume, because the existing full-disk tests inject the failure and cannot show what else breaks. That decision paid off: the real full disk found two defects that the injected faults could not.
- "All type of autopilots" is read as MAVLink 2, which covers ArduPilot, PX4 and other open autopilots. Non-MAVLink systems are out of scope and are named as such. The specification is a document only: the controls stay disabled and the architecture test that enforces that is unchanged.

| Change | Why |
|---|---|
| `tests/.../Performance/PerformanceTests.cs` (3 tests, Category=Performance): telemetry latency and throughput while recording; typical queries with 400,000 records, 201 flights and 50,000 audit events; geofence validation at the waypoint limit and a GeoJSON import near the feature limit | Blueprint 12 targets ("under 200 ms for typical indexed queries", 5–10 Hz display, map/GIS responsiveness) had never been measured |
| `tests/.../Performance/StoragePressureTests.cs` (Category=StoragePressure) and a new CI job "Full-disk test (Linux)" that mounts a 16 MB tmpfs | Phase 8 task "Test storage pressure" on a real full disk. Linux is used because a hosted runner can mount a small volume |
| `TestDatabase`, `SecurityHarness` and `FlightRig` take an optional parent folder | So the full-disk test can put its database on the small volume |
| `AuthorizationService`: a full disk no longer fails the permission check when only the activity time cannot be saved (R-2) | On a real full disk, even Stop recording and reading history failed. The other checks have already passed, and an unsaved activity time can only shorten the idle timeout |
| `SqliteDatabaseMaintenance.BackupAsync` deletes an incomplete backup file on failure (R-3) | A full disk left a half-written file that looked like a backup |
| `FlightRecorder`: Stop tries again to save the Interrupted status and reason (R-4) | On a full disk the first attempt also fails; the user may have freed space by the time they press Stop |
| `NtsGeometryService`: cached prepared geometry, indexed point-in-area locator, bounding-box rejection (R-5) | Validating the largest mission against large zones took 2.4 s; now about 0.2 s with identical results |
| `SensitivePropertyMasker` in the Serilog pipeline, with tests (R-1) | Safety net so that a future log call cannot write a password, token or key |
| `UiAutomationTests` prints the start-up time | Blueprint 12 cold-start target |
| `docs/security/SECURITY_ASSESSMENT.md`, `docs/security/REMEDIATION.md`, `docs/testing/PERFORMANCE_REPORT.md` | Phase 8 deliverables |
| `docs/safety/FLIGHT_COMMAND_SAFETY_SPEC.md` and ADR-0015 (Proposed) | The owner's condition before flight-command code. Covers autopilots, identity and signing, pre-send conditions, the exact MAVLink command for each control, retries and acknowledgements, confirmations, audit, hazards and acceptance tests, with four questions for the owner |

### Verification

- Linux: the whole solution builds with 0 warnings and 0 errors, and the format check is clean. All Domain, Application, Architecture and Infrastructure tests pass, including the 3 performance tests. The full-disk test passes on a 16 MB tmpfs.
- Windows CI runs everything, including the start-up measurement, and the new Linux job runs the full-disk test. See the PR checks.
- `dotnet list package --vulnerable --include-transitive`: none. Licences of all 45 runtime packages reviewed: MIT, Apache-2.0 or BSD-3-Clause.

### Open items

- Owner: approve the flight-command safety specification and answer its four questions (Abort behaviour, signing, who may command, first vehicle).
- Owner: S-1 (application roles are not a boundary between Windows users) and S-3 (encryption at rest). Both have recommendations in the assessment.
- Phase 9: folder permissions set by the installer (S-2), and signed installer and updates (S-4).

**First Windows CI run:** the Phase 7 soak test failed with "Managed memory grew by 109,614 KB". The cause was the new performance tests, not a leak. xUnit runs test classes in parallel, and the soak test measures memory for the whole process, so it also counted the 400,000-record seed and the 21 MB GeoJSON import running beside it. The same failure reproduced on Linux. The soak, performance and full-disk tests now share a collection that runs alone (`RunAlone`), which also keeps the timings free of interference. CI also prints the performance output in a separate step, because xUnit shows a test's output only when it fails.

**Second Windows CI run:** `Database_busy_is_retried_without_losing_data` reported 12 dropped records after a 14 s run. Those records were not lost to the busy retries. On that heavily loaded runner, writing the backlog after Stop took longer than the default 10 s flush limit, and records left when the limit expires are also counted as dropped. That is correct product behaviour, but not what this test checks, so the test now allows 120 s for the stop flush. No product code changed.

## Entry 12: Phase 9 (deployment and release)

**Task:** Phase 9 of the blueprint: build the release configuration, sign the installer, test clean install, upgrade, rollback and offline operation, and write the user and administrator documentation. Deliverables: signed installer, release notes, deployment guide, support diagnostics guide. The owner also asked for a release he can download and install on a Windows laptop (2026-12-17).

**Approach:**
- Make the release need nothing on the PC: a self-contained `win-x64` publish, so "starts without developer tools" is true by construction and is then proven by a test that removes .NET from the test machine.
- Build the installer with Inno Setup. MSIX will not install unsigned, and there is no certificate yet. WiX v5 and later ask revenue-earning users for a fee. Inno Setup produces one `setup.exe` that also installs silently. Its author also asks commercial users to buy a licence, though not strictly required; the first CI run showed "Non-commercial use only", so this is now an owner decision in ADR-0016.
- Test the installer on a second, clean Windows runner that never built the code, so leftovers from the build cannot hide a missing file.
- Make releases come only from the full pipeline: the release workflow calls the same CI workflow (every test, then the installer test) and publishes only if all of it passes.
- Keep signing honest: a signing step that runs when a certificate is supplied as repository secrets, and otherwise a clearly unsigned build with a published SHA-256 checksum.

**Changes:**

| File | Change | Why |
|---|---|---|
| `Directory.Build.props` | Version 0.9.0; `InformationalVersion` can carry a label such as `-rc.1` | Phase 9 version; the release workflow labels pre-releases |
| `src/TrigunAeroOS.Desktop/*.csproj`, `src/TrigunAeroOS.AdminTool/*.csproj`, lock files | `RuntimeIdentifiers` `win-x64`; lock files regenerated | Self-contained publish with locked restores. The lock files also pick up the new project version |
| `installer/TrigunAeroOS.iss` | New Inno Setup script | Program Files install, Start menu shortcut, shared data folder with explicit permissions, data kept on uninstall, fixed AppId for in-place upgrades, optional signing |
| `installer/THIRD-PARTY-NOTICES.txt` | New | The installer now redistributes the .NET runtime and every package; their copyright lines and licence texts go with them (BSD-3 and Apache-2.0 require it) |
| `scripts/package.ps1` | New | Publishes, optionally signs, builds the installer and `SHA256SUMS.txt` |
| `scripts/test-install.ps1` | New | Installer acceptance test: clean install, start, upgrade with data kept, start with the app's network blocked, rollback, uninstall with data kept, reinstall; checks files, shortcut, uninstall entry, version, data-folder permissions and logs |
| `.github/workflows/ci.yml` | Builds the installer instead of the ZIP; new "Installer test (Windows)" job; callable by the release workflow; concurrency group includes the workflow name | Phase 9 acceptance runs on every push; a release run must not cancel normal CI |
| `.github/workflows/release.yml` | New | Tag `v*` or manual run → full CI → GitHub release with the installer and checksum; labelled versions are pre-releases |
| `.gitattributes` | `.iss` and installer text files use CRLF | Windows-native files for the installer |
| `docs/DECISIONS/0016-…` | New ADR (Proposed) | Records the installer, permissions, signing and release choices and the owner decisions they need |
| `docs/USER_GUIDE.md`, `docs/deployment/DEPLOYMENT_GUIDE.md`, `docs/support/SUPPORT_DIAGNOSTICS_GUIDE.md`, `docs/release/RELEASE_NOTES_0.9.0.md` | New | Phase 9 deliverables |
| `docs/security/SECURITY_ASSESSMENT.md`, `docs/testing/DEFECTS.md`, `LICENSES.md`, `README.md`, `AppDataPaths.cs` comment | Updated | S-2 fixed; S-4 waits for a certificate; K-6 mostly done; new redistributed and build-tool licences; how to install and release |

**Decisions and their reasons:**
- **Data folder permissions (S-2).** Inheritance from ProgramData is removed. SYSTEM and Administrators get full control and local Users get modify. ProgramData's default lets only the creator of a file change it, which breaks the shared folder that ADR-0007 requires and the single-copy lock (K-6). Explicit permissions also stop a later change to ProgramData from changing this folder. Every local user being able to change the data is the consequence of ADR-0007 plus S-1, and is written into the guides.
- **Rollback** is "install the older setup". It works while the database schema is unchanged. When a schema changed, the older app refuses the newer database by design, and the deployment guide gives the steps to restore the automatic pre-migration backup.
- **Upgrade test on the first release.** No earlier installer exists, so CI builds a second installer from the same code labelled `-alpha.0` as a stand-in. That proves in-place upgrade, data retention and a single uninstall entry. Real cross-version upgrades are tested from the next release on.
- **Offline.** The test blocks the app's inbound and outbound network in Windows Firewall and starts it. Blocking the whole runner would cut CI off from GitHub.
- **Pinned Inno Setup 6.7.1** through Chocolatey, used only if the runner does not already have Inno Setup 6.

### Open items

- Owner: confirm ADR-0016 (Inno Setup and whether to buy its commercial licence, permissions), and provide a code-signing certificate for signed releases (S-4).
- Flight-command code stays on hold until the owner approves the safety specification.

**Fixes after the first Windows CI runs:**
- `ApplicationInfoProviderTests` expected the version to start with a hard-coded `0.7.0`. It now compares with the assembly's own version, so a version bump never breaks it.
- The installer script was corrupted by a faulty scripted edit (every character repeated the comment block), so Inno Setup refused it. It was rewritten whole.

## Entry 13: Read-only MAVLink link to real drones, and flight controls for the simulator

**Task:** The owner asked how to connect an actual drone, then "then do the next step" (2026-12-17): a receive-only MAVLink 2 link over a USB/serial telemetry radio and UDP for ArduPilot and PX4, plus a fix for Mission Control saying "No vehicle" while connected with an empty mission list. He then asked to "use those buttons to control the simulator drone through controller" and chose "Buttons plus a gamepad": the strip's buttons and an Xbox-compatible gamepad fly the built-in simulator; real drones stay read-only until the safety specification is approved.

**Approach:**
- Reuse the existing receive-only pipeline: a MAVLink decoder and two new transports plug into `TelemetryConnectionManager` exactly like the simulator and replay, so validation, staleness, recording and the live picture work unchanged.
- Keep real links provably receive-only: no write or send anywhere, checked by architecture tests on the compiled IL rather than by naming conventions.
- Give the buttons something real to act on without touching real vehicles: a controllable simulated vehicle inside the app, and a control service that refuses unless that simulator is the live link.
- Avoid a new dependency for the gamepad: Windows' own XInput, read only.
- Build every MAVLink test vector with pymavlink (script below) so the tests check against the reference implementation, not against my reading of the spec.

**Changes:**

| File | Change | Why |
|---|---|---|
| `Infrastructure/Telemetry/Mavlink/MavlinkDecoder.cs` | New `mavlink/2` decoder: v1/v2 framing, CRC with CRC_EXTRA, HEARTBEAT, SYS_STATUS, ATTITUDE, GLOBAL_POSITION_INT, VFR_HUD; locks onto the first autopilot | ArduPilot and PX4 both speak MAVLink; these five messages give position, altitude, attitude, speed and battery |
| `Infrastructure/Telemetry/Transports/SerialPortTransport.cs`, `UdpListenTransport.cs` | New, read-only | Telemetry radios and USB cables are serial ports; SITL, companion computers and network radios use UDP |
| `Infrastructure/Telemetry/TelemetryChannelFactory.cs`, `Application/Abstractions/Telemetry/ITelemetryTransport.cs` | Serial and UDP profiles, port/baud validation, `ITelemetrySourceCatalog` for the port list | Refuse bad settings before anything opens; screens list ports without touching hardware |
| `Application/Settings/*`, `config/appsettings.json` | Serial/Udp allowed; `UdpBindAddress`; `Controllable` scenario | Configurable, validated |
| `Infrastructure/Simulation/SimulatedVehicle.cs`, `Transports/ControllableSimulatorTransport.cs`, `Application/Abstractions/Simulation/ISimulatedVehicle.cs` | New controllable simulated multicopter | Something for the buttons to fly that cannot be a real vehicle |
| `Application/Simulation/SimulatorControlService.cs` | New: permission check, only with the controllable simulator, audit event per command | Same rules a real command path would need, applied to the simulator |
| `Application/Abstractions/Input/IGamepad.cs`, `Application/Simulation/GamepadSimulatorControl.cs`, `Infrastructure/Input/XInputGamepad.cs` | New gamepad mapping (testable on any OS) and XInput reader | Owner chose gamepad control; mapping logic lives in Application so it is tested on Linux |
| `Application/Telemetry/TelemetryConnectionManager.cs` | `CurrentProfile`, `CurrentSourceId` | The screens need to know what is connected (for the vehicle name and whether controls apply) |
| `Desktop/ViewModels/Pages/FlightOperationsViewModel.cs`, `Views/PageTemplates.xaml` | New sources (controllable simulator, serial with port/baud/refresh, UDP with port), hints, last error shown; recording source `Live` for MAVLink | Owner can connect a drone from the screen |
| `Desktop/ViewModels/Pages/MissionControlViewModel.cs`, `Views/PageTemplates.xaml`, `Themes/Theme.xaml` | Strip buttons call the simulator command, enabled only when it applies; header shows mode, height and gamepad; vehicle name falls back to the connected source; "No missions yet" hint | Owner's choice; his bug report |
| `Desktop/ViewModels/ShellViewModel.cs`, `Views/ShellWindow.xaml.cs`, `DesktopServices.cs` | 20 Hz gamepad poll, only while the controllable simulator is connected, with a re-entrancy guard | Smooth stick control without work when it cannot apply |
| `tests/…/MavlinkDecoderTests.cs`, `LiveLinkAndSimulatorControlTests.cs` | New (14 + 19 tests) | Decoder against pymavlink frames; UDP end to end; bad settings; a whole simulated flight with audit; viewers refused; gamepad press/hold/combination/unplug; XInput mapping |
| `tests/…/LayeringTests.cs`, `DesktopSourceTests.cs` | New: simulator controls hold no transport, port or socket; serial/UDP links never call write/send (IL scan, with a check that the scan sees their reads). Replaced "buttons stay disabled" with "buttons fly the simulator only" | Turns the guardrail into something CI enforces |
| `tests/…/AppSettingsValidatorTests.cs`, `UiAutomationTests.cs` | Serial/UDP now valid, TCP still refused; UI test opens the serial option, flies the simulator with the strip and captures screenshots 19 and 20 | Updated behaviour; proof on the real window |
| `Directory.Packages.props`, Infrastructure csproj, lock files, `LICENSES.md`, `installer/THIRD-PARTY-NOTICES.txt` | `System.IO.Ports` 10.0.15 (MIT, .NET Foundation) | Serial ports; attribution |
| `docs/DECISIONS/0017-…`, `docs/COMPATIBILITY.md`, `docs/USER_GUIDE.md`, `README.md` | New ADR (Proposed); what connects; how to connect a drone and fly the simulator | Record and explain |

**Decisions and their reasons:**
- **No stream requests or GCS heartbeat.** They are transmissions, and the owner's instruction was read-only. ArduPilot users set stream rates once; the guide says how. Sending them is listed as an owner decision.
- **Sequence checks off for MAVLink.** Several components share a link with independent counters; per-system checks would report false gaps.
- **Abort holds, never cuts motors**, following the safety specification's recommendation, even in the simulator, so operators rehearse the behaviour a real command would have.
- **XInput, not a gamepad package.** No new dependency or licence; the cost is that some non-Xbox USB pads are not seen (written in the guide).
- **Unknown MAVLink message skipping.** A frame with an unknown id is skipped whole only when the next byte is a frame start or the end of the data; otherwise one byte at a time. A fake start byte inside a payload otherwise swallowed the next real frame (found by the corrupted-stream test).

**Test vectors** come from this pymavlink 2.4 script (run with `MAVLINK20=1`):

```python
from pymavlink.dialects.v20 import common as m2
from pymavlink.dialects.v10 import common as m1
import io
def mk(mod, sysid, compid): return mod.MAVLink(io.BytesIO(), srcSystem=sysid, srcComponent=compid)
v = mk(m2, 1, 1)
v.heartbeat_encode(2, 3, 0x81, 4, 3).pack(v)                       # quad, ArduPilot, armed
v.sys_status_encode(0, 0, 0, 500, 15800, -1, 0, 0, 0, 0, 0, 0, 76).pack(v)
v.attitude_encode(1000, 0.1, -0.2, 1.5, 0, 0, 0).pack(v)
v.global_position_int_encode(1000, 123456789, -456789012, 150000, 50000, 300, -400, 10, 9000).pack(v)
v.vfr_hud_encode(5.0, 4.5, 90, 40, 150.0, 0.5).pack(v)
# plus a GCS heartbeat (sysid 255), a second vehicle (sysid 2) and MAVLink 1 frames from m1
```

### Open items

- Owner: confirm ADR-0017 and its provisional defaults; decide whether the app may send stream-rate requests and a GCS heartbeat; decide whether UDP should listen only on this PC by default.
- Not yet tested against real hardware; the first flight with a real radio is the owner's test. Commands to real vehicles still wait for the safety specification.
- Earlier open items are unchanged (signing certificate, Inno Setup licence, ADR-0016 permissions, S-1/S-3).

**Release 0.10.0 (owner: "Merge and release", 2026-12-17):** version raised to 0.10.0 in `Directory.Build.props` so the app reports the released version, and `docs/release/RELEASE_NOTES_0.10.0.md` added (the release workflow requires notes for the version).

## Entry 14: "Clear path" button on Mission Control, and a demo-video workflow

**Task:** The owner asked how to delete the previous path on the Mission Control map, then asked for the button I offered ("have you added the refresh button for path cleaing", 2026-12-17). Earlier the same day he asked for a demo video of 0.10.0.

**Approach and changes:**

| File | Change | Why |
|---|---|---|
| `Desktop/Presentation/TelemetryHistory.cs` | `ClearPositions()` forgets drawn positions but keeps altitudes | Clearing the trail should not also empty the altitude chart |
| `Desktop/ViewModels/LiveStatusViewModel.cs` | `ClearTrack()` | One place that owns the live picture |
| `Desktop/ViewModels/Pages/MissionControlViewModel.cs`, `Views/PageTemplates.xaml` | "Clear path" toolbar button (refresh icon) with a tooltip and a confirmation message | Owner's request; it says plainly that recorded flights are not affected |
| `tests/…/PresentationTests.cs`, `UiAutomationTests.cs` | Clearing keeps altitudes and a new trail starts; the button empties the map's trail in the real window | Behaviour check |
| `.github/workflows/demo-video.yml`, `tests/…/DemoRecordingTests.cs` | A workflow that drives the real app on Windows (plan a mission, show the drone sources, fly the controllable simulator, show the recorded flight), saves captioned frames, and encodes an MP4 on Linux | Produces the owner's demo video. The test does nothing unless `TRIGUN_DEMO_DIR` is set, so normal CI is unchanged |

**Decision:** the trail is an in-memory picture only. Clearing it never touches the flight recorder or the database.

## Entry 15: Street map (OpenStreetMap) with an offline tile cache; release 0.11.0

**Task:** The owner asked "what about the location map" and agreed to an OpenStreetMap street map with an offline cache, satellite later (2026-12-17). He then asked to "merge and create a new release".

**Approach:** keep network and disk work in Infrastructure behind an Application interface, keep the screens' drawing in the existing map control, and follow the OpenStreetMap tile usage policy by construction (and test it), since the public server can block clients that do not.

**Changes:**

| File | Change | Why |
|---|---|---|
| `Application/Abstractions/Maps/IMapTileProvider.cs`, `Application/Maps/WebMercator.cs` | Tile interface; XYZ / Web Mercator maths | Screens ask for tiles without touching the network or disk; the maths is tested on Linux |
| `Application/Settings/AppSettings.cs`, `AppSettingsValidator.cs`, `config/appsettings.json` | `MapTiles` settings with validation (https template with {z}/{x}/{y}, credit required, 1–4 downloads) | Switchable provider; can be turned off completely |
| `Infrastructure/Maps/CachingTileProvider.cs` | Disk cache with expiry/ETag, revalidation, stale-while-offline, 2 downloads at a time, one download per tile, pauses after failures and refusals, image check, size-limited cache | Offline use in the field and the usage policy |
| `Desktop/ViewModels/MapBasemap.cs`, `PageViewModel.cs`, `ShellViewModel.cs`, `DesktopServices.cs`, `IUserPreferenceStore.cs` | Shared Plain/Street choice (remembered per user), decoded tiles kept in memory, redraw on arrival | Every map shows the same background |
| `Desktop/Controls/MapView.cs`, `Views/PageTemplates.xaml` | Tiles drawn under the overlays through the same projection, coarser stand-ins while loading, wash for readability, clickable "© OpenStreetMap contributors"; Plain / Street / Satellite (disabled) on Mission Control and Mission Planner | The owner's request; required credit |
| `tests/…/CachingTileProviderTests.cs`, `AppSettingsValidatorTests.cs` | Cache reuse, revalidation with 304, offline fallback and pause, refusal back-off, User-Agent and at most two at once, single download per tile, invalid/too-deep/non-image tiles, cache trimming, tile maths | Behaviour and policy checks without contacting a real server |
| `docs/DECISIONS/0018-…`, user and deployment guides, COMPATIBILITY, LICENSES, README, `RELEASE_NOTES_0.11.0.md`, version 0.11.0 | Record, explain, release | |

**Decisions and their reasons:**
- **No "download this area" button.** OpenStreetMap's policy forbids bulk downloads from its server. Offline use comes from viewing an area first; a real area download needs a provider that allows it (owner decision in ADR-0018).
- **Street by default.** It is what the owner asked for; Plain needs one click and is remembered.
- **Privacy:** viewing a new area tells the tile server roughly where the user is looking. This is stated in the ADR and guides, with the setting that turns it off.
- **Projection:** the overlays keep their equirectangular projection; tile corners go through it. At mission scale (a few kilometres) the difference from Web Mercator is far below a pixel.


## Entry 16: End-to-end street map check

**Task:** The owner asked to "test the app and let me know map is working" (2026-12-21).

**Approach:** the WPF app cannot run in the Linux workspace, so a new Windows workflow starts the real app against the real OpenStreetMap server and saves screenshots. The simulator's home (10° N 20° E) is open desert, where a working map looks like plain land, so the check plans a mission over central Chennai and feeds the app real MAVLink 2 packets over UDP from a stand-in drone circling there. That also exercises the real-drone link (ADR-0017) on the way.

**Changes:**

| File | Change | Why |
|---|---|---|
| `tests/…/StreetMapTests.cs` | Street tiles download for the Mission Planner; the MAVLink drone, its trail and the mission draw on Mission Control over streets; zooming in downloads finer tiles; Plain still works; after a restart the same place draws from the cache with no new downloads | The owner's question, answered by checks rather than by eye alone. Does nothing unless `TRIGUN_MAP_TEST_DIR` is set, so normal CI does not depend on the internet |
| `.github/workflows/street-map-check.yml` | Runs that test on windows-latest (by hand, or when map code changes on a working branch) and prints the screenshots into the log | Screens are reviewed from the job log |
