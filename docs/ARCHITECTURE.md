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

## What exists after Phase 1

- **Configuration** (`Infrastructure/Configuration`): layered settings with a strict `.env` parser, an allow-list of `APP_*` variables, and an environment switch that defaults to Production. See [ADR-0004](DECISIONS/0004-configuration-and-secrets.md).
- **Settings validation** (`Application/Settings`): `AppSettings` is validated at startup; the shell shows a safe error and exits if it is invalid.
- **Build information** (APP-007): `IApplicationInfoProvider` reports product, version, environment and runtime.
- **Desktop shell**: a generic host, DI and a single window that displays build information. It has no commands.

## What comes next

Phase 2 (database and backend foundation) adds domain entities, SQLite with migrations, repositories, transactions and structured file logging. It starts only after owner approval.
