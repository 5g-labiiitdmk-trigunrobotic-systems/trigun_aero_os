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

## What comes next

Phase 4 (core functionality, blueprint section 19) starts only after owner approval.
