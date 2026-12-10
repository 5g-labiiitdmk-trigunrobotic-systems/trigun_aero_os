# Architecture overview

Trigun AeroOS is a **modular monolith**: one Windows desktop process made of a few focused .NET projects that talk through interfaces and in-process application events. See the blueprint (sections 4 and 5) for the full design and [ADR-0002](DECISIONS/0002-modular-monolith-and-layering.md) for the rules this repository enforces.

## Layers and dependency direction

```mermaid
flowchart BT
    DOMAIN[Domain]
    CONTRACTS[Contracts]
    APP[Application]
    INFRA[Infrastructure]
    DESKTOP[Desktop]

    APP --> DOMAIN
    APP --> CONTRACTS
    INFRA --> APP
    INFRA --> DOMAIN
    DESKTOP --> APP
    DESKTOP --> CONTRACTS
    DESKTOP -. composition root only .-> INFRA
```

| Project | Target | Responsibility | May reference |
|---|---|---|---|
| Domain | net10.0 | Entities, value objects, invariants | nothing in the solution; no framework packages |
| Contracts | net10.0 | DTOs, events, versioned formats | nothing in the solution |
| Application | net10.0 | Use cases, authorization, validation, interfaces | Domain, Contracts, `Microsoft.Extensions.*.Abstractions`/Options |
| Infrastructure | net10.0 | Configuration, SQLite, transports, GIS, media, OS security | Application, Domain |
| Desktop | net10.0-windows | WPF views, view models, composition root | Application, Contracts; Infrastructure only in `Composition/` |

`TrigunAeroOS.Architecture.Tests` checks these rules on every build.

## What exists so far

**Phase 1**

- **Configuration** (`Infrastructure/Configuration`): layered settings with a strict `.env` parser, an allow-list of `APP_*` variables, and an environment switch that defaults to Production. See [ADR-0004](DECISIONS/0004-configuration-and-secrets.md).
- **Settings validation** (`Application/Settings`): `AppSettings` is validated at startup; the shell shows a safe error and exits if it is invalid.
- **Build information** (APP-007): `IApplicationInfoProvider` reports product, version, environment and runtime.

**Phase 2**

- **Domain model** (`Domain/`): `User`, `VehicleProfile`, `Mission` with ordered `Waypoint`s, `FlightSession` with an explicit state machine, append-only `AuditEvent`, and the `GeoCoordinate` value type. Entities check their own invariants and refuse corrupt data on load.
- **Persistence contracts** (`Application/Abstractions/Persistence`): repositories, `IUnitOfWork` for transaction boundaries, `IDatabaseMaintenance`, `PersistenceException`.
- **SQLite implementation** (`Infrastructure/Persistence`): migrations, repositories, unit of work, integrity check, backup and restore. See [DATABASE.md](DATABASE.md) and [ADR-0008](DECISIONS/0008-local-persistence-design.md).
- **Recovery scan** (`Application/FlightLogs/FlightSessionRecoveryService`): closes sessions left `Recording` after a crash.
- **Data folders and logging** (`Infrastructure/FileStorage`, `Infrastructure/Logging`): one data root with the blueprint's subfolders, and daily structured JSON log files. See [ADR-0007](DECISIONS/0007-data-location-and-retention.md).
- **Desktop startup** now prepares the database and runs the recovery scan off the UI thread before showing the shell, and shows a safe error if the database cannot be opened.

**Phase 3**

- **Security rules** (`Domain/Security`): `Permission`, the `RolePermissions` matrix, `PasswordPolicy`, `LockoutPolicy`, `UserCredential` and `UserSession` with idle and absolute timeouts.
- **Security services** (`Application/Security`, `Application/Users`): `AuthenticationService` (sign-in, lock, unlock, password change, session checks), `AuthorizationService` (the single deny-by-default enforcement point, which re-reads the database on every call), `FirstRunSetupService`, `UserAdministrationService`, `AdministratorRecoveryService`. `AuditQueryService` and `DatabaseAdministrationService` show the pattern later features follow: check a permission first, then act.
- **Infrastructure**: `Argon2idPasswordHasher` behind `IPasswordHasher`, migration `0002_identity.sql`, credential and session repositories, and a Windows elevation check.
- **Desktop**: minimal first-run, sign-in, change-password, lock and user-administration pages; a 30-second session timer and throttled activity tracking.
- **AdminTool**: a console tool for administrator password recovery, usable only with Windows administrator rights.

See [ADR-0009](DECISIONS/0009-authentication-and-authorization.md).

**Phase 4**

- **Telemetry pipeline** (`Application/Telemetry`, `Application/Abstractions/Telemetry`): receive-only `ITelemetryTransport`, `ITelemetryDecoder` parser boundary, `TelemetryConnectionManager` with an explicit connection state machine, backoff with jitter, read timeouts and bounded subscriber queues, `TelemetryState` with per-field validity and monotonic-clock freshness, and `TelemetryDiagnostics` counters.
- **Simulator and replay** (`Infrastructure/Telemetry`): the project's own [trigun-sim/1](formats/trigun-sim-v1.md) decoder, a simulator with a fault-injection mode, and a `.tsim` replay transport confined to the `Flights` folder.
- **Vehicles and missions** (`Domain/Vehicles`, `Domain/Missions/Validation`, `Application/Missions`): documented `VehicleLimits`, layered `MissionValidator`, stored validation history, readiness derived from a content fingerprint, and the [mission-v1](formats/mission-v1.md) file format.
- **GIS** (`Infrastructure/Gis`, `Application/Maps`): GeoJSON inspection and import with NetTopologySuite; other formats recognised and refused.
- **Storage**: migration `0003_core_data.sql`.

See [ADR-0010](DECISIONS/0010-core-functionality-design.md) and [COMPATIBILITY.md](COMPATIBILITY.md).

**Phase 5**

- **Recording** (`Application/FlightLogs`): `FlightRecorder` with its own bounded queue, batched checkpoints, busy retries, a full-disk stop, and fair sharing of the write lock; recovery that marks interrupted sessions `Recovered` or `Corrupt`.
- **History, export and replay** (`Application/FlightLogs`, `Application/Replay`): history search and SQL summaries; [trigun-flight/1](formats/trigun-flight-v1.md) and [CSV](formats/flight-csv-v1.md) exports with SHA-256 sidecars through `IManagedFileStore`; `SessionReplay` with its own replay clock and no path to a transport.
- **Geofences** (`Domain/Geofences`, `Application/Missions/GeofenceService`, `Infrastructure/Gis/NtsGeometryService`): shape checks, point location and leg checks feeding mission validation.
- **Video** (`Application/Video`, `Infrastructure/Video`): receive-only `IVideoProvider`, a test-pattern provider and `VideoStreamMonitor`.
- **Diagnostics and audit** (`Application/Diagnostics`, `Application/Audit`): one health snapshot with warnings, and filtered audit search.
- **Storage**: migration `0004_flight_data.sql`.

See [ADR-0011](DECISIONS/0011-flight-data-replay-geofences-video.md).

**Phase 6**

- **Screens** (`Desktop/Views`, `Desktop/Themes`, `Desktop/Controls`): the shell (header status, side menu, status bar) and nine pages laid out from the owner's mockup. `MapView`, `LineChart` and `ArcGauge` are drawn in code, with no third-party UI package.
- **View models** (`Desktop/ViewModels`): one per page, using Application services only, gathered in `DesktopServices`. `LiveStatusViewModel` copies the live picture from memory twice a second. Formatting and status rules are pure functions in `Desktop/Presentation`.
- **Automatic sign-in** (`Application/Security`): `Security:SignInMode` (`Automatic` by default) opens the app as the local administrator in an audited session.
- **Flight controls** are drawn but disabled until a safety specification is approved.

See [ADR-0012](DECISIONS/0012-desktop-ui-from-owner-mockup.md).

**Phase 7**

- **One running copy** (`Infrastructure/FileStorage/DataFolderLock`): the data folder is locked while the app runs ([ADR-0013](DECISIONS/0013-one-running-copy-per-data-folder.md)).
- **Start-up and shutdown** (`Desktop/Composition/AppStartup`, `AppShutdown`): shared by the app and its UI automation test; the exit handler waits for shutdown to finish.
- **Replay backpressure:** replay waits for its reader instead of dropping frames.
- **Tests:** [test report](testing/TEST_REPORT.md) and [defect list](testing/DEFECTS.md).

## What comes next

The flight-command safety specification, once the owner names the autopilot. Phase 8 (security and performance, blueprint section 19) starts only after owner approval.
