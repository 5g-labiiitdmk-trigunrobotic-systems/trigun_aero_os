# ADR-0003: Technology baseline and dependency policy

- **Status:** Accepted
- **Date:** 2026-12-04
- **Requirements:** blueprint 4.1, 18

## Context

The blueprint recommends C#, .NET 10 LTS, WPF, CommunityToolkit.Mvvm, Microsoft.Extensions DI/Configuration, Serilog, SQLite, xUnit and others, and asks that versions be pinned, lock files committed and licenses reviewed.

## Decision

**Adopted in Phase 1**

| Concern | Choice |
|---|---|
| SDK | .NET 10 SDK, `global.json` 10.0.100 with `rollForward: latestFeature` (stays on 10.0) |
| UI | WPF on `net10.0-windows` |
| MVVM | CommunityToolkit.Mvvm 8.4.2 |
| Host, DI, configuration, options, logging abstractions | Microsoft.Extensions.* 10.0.15 |
| Tests | xUnit 2.9.3 with Microsoft.NET.Test.Sdk 18.12.0 and coverlet |
| Database (Phase 2) | Microsoft.Data.Sqlite 10.0.15 (bundles SQLitePCLRaw / e_sqlite3), see ADR-0008 |
| Logging (Phase 2) | Serilog 4.4.2, Serilog.Extensions.Hosting 10.0.0, Serilog.Sinks.File 8.0.0, Serilog.Formatting.Compact 3.1.0 |

**Deferred to the phase that needs them** (each needs a license review first, see LICENSES.md): Argon2id library (3), NetTopologySuite, GDAL/OGR, Mapsui (4), FFmpeg (5), FlaUI (6), BenchmarkDotNet (8), installer tooling (9). A mocking library (NSubstitute or Moq) is added with the first test that needs one; NSubstitute is preferred.

**Dependency policy**

- Central package management in `Directory.Packages.props`; projects never state versions.
- `packages.lock.json` committed for every project; CI restores with `--locked-mode`.
- NuGet audit on restore (all, including transitive), plus a CI vulnerable-package check.
- New packages are recorded in `LICENSES.md` with their license before merge.

xUnit v2 was chosen over v3 because it is the most widely supported runner across Visual Studio, Rider and CI today. Moving to v3 is a mechanical change if wanted later.

## Consequences

The build is reproducible and package drift is visible in review. Updating a package means updating the version and regenerating lock files (`dotnet restore --force-evaluate`).
