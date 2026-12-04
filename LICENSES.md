# Third-party dependencies

Every dependency must be reviewed before it is added (blueprint section 18): license, commercial redistribution rights, native binary rules, maintenance status, pinned version and attribution notices.

The product's own license is not decided yet (see ADR-0006). Until it is, treat the code as proprietary, all rights reserved, and add only permissively licensed dependencies (MIT, Apache-2.0, BSD).

## Runtime dependencies

| Package | Version | License | Used by | Notes |
|---|---|---|---|---|
| CommunityToolkit.Mvvm | 8.4.2 | MIT | Desktop | MVVM source generators |
| Microsoft.Extensions.Hosting | 10.0.15 | MIT | Desktop | Generic host, DI, logging |
| Microsoft.Extensions.Configuration (+ .Json) | 10.0.15 | MIT | Infrastructure | Layered configuration |
| Microsoft.Extensions.Options (+ .ConfigurationExtensions) | 10.0.15 | MIT | Application, Infrastructure | Settings binding and validation |

## Test-only dependencies (not redistributed)

| Package | Version | License |
|---|---|---|
| Microsoft.NET.Test.Sdk | 18.12.0 | MIT |
| xunit | 2.9.3 | Apache-2.0 |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 |
| coverlet.collector | 10.1.1 | MIT |

## Planned dependencies needing review before use

| Dependency | Phase | Concern |
|---|---|---|
| Microsoft.Data.Sqlite / SQLitePCLRaw | 2 | MIT / Apache-2.0; SQLite itself is public domain. Confirm native bundle. |
| Serilog (+ sinks) | 2 | Apache-2.0. |
| Argon2id library | 3 | Choose a maintained, reviewed implementation; check license and audit history. |
| NetTopologySuite | 4 | BSD-3-Clause / EDL. |
| GDAL/OGR | 4 | MIT/X core, but native builds pull in drivers with other licenses (some GPL/LGPL). Needs a build-specific review. |
| Mapsui | 4 | MIT. Tile sources have their own terms of use. |
| FFmpeg | 5 | LGPL or GPL depending on build flags; codec patents. Legal review required before shipping. |
| FlaUI | 6 | MIT. |
| BenchmarkDotNet | 8 | MIT. |
| Installer tooling (MSIX or WiX) | 9 | WiX is MS-RL; check obligations. |
