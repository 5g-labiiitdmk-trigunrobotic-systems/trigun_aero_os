# ADR-0002: Modular monolith and layering rules

- **Status:** Accepted
- **Date:** 2026-12-04
- **Requirements:** blueprint 4.2, 5.2, 5.3

## Context

The blueprint chooses a Clean/Onion-inspired modular monolith (Proposed) and states that Domain must not depend on WPF, SQLite, GDAL, media libraries or transports. Its dependency diagram (5.3) shows Desktop depending on Application and Contracts only, but a WPF application has to construct Infrastructure services somewhere.

## Decision

1. Five projects: Domain, Contracts, Application, Infrastructure (all `net10.0`) and Desktop (`net10.0-windows`).
2. Allowed references:
   - Domain: none in the solution, and no `Microsoft.Extensions.*` packages.
   - Contracts: none in the solution.
   - Application: Domain and Contracts, plus Options/DI abstractions.
   - Infrastructure: Application and Domain.
   - Desktop: Application and Contracts. It also references Infrastructure, but **only `Composition/` may use Infrastructure types**, to register services in the DI container.
3. Domain, Contracts and Application stay platform-neutral (`net10.0`) so their tests run on any OS.
4. `TrigunAeroOS.Architecture.Tests` enforces rules 2 and 3 on every build. Desktop's internal rule (only `Composition/`) is enforced by review until a Windows-targeted architecture test is added.
5. No separate processes or local HTTP API until a demonstrated need exists (blueprint 4.2, 9.3).

## Consequences

Business logic is testable without Windows or hardware. Adding a project means adding its rules to the architecture tests. Reversing this means splitting projects further, which the interfaces already allow.
