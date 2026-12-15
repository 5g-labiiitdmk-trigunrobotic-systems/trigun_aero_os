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
| Microsoft.Extensions.Logging.Abstractions | 10.0.15 | MIT | Application, Infrastructure | Logging interfaces |
| Microsoft.Data.Sqlite | 10.0.15 | MIT | Infrastructure | SQLite ADO.NET provider |
| SQLitePCLRaw.bundle_e_sqlite3 (+ core, lib, provider) | 2.1.13 (transitive) | Apache-2.0 | Infrastructure | Ships the native `e_sqlite3` library. SQLite itself is public domain. |
| Serilog | 4.4.2 | Apache-2.0 | Infrastructure | Structured logging |
| Serilog.Sinks.File | 8.0.0 | Apache-2.0 | Infrastructure | Rolling log files |
| Serilog.Formatting.Compact | 3.1.0 | Apache-2.0 | Infrastructure | CLEF JSON log format |
| Serilog.Extensions.Hosting | 10.0.0 | Apache-2.0 | Desktop, AdminTool | Connects Serilog to the generic host |
| Konscious.Security.Cryptography.Argon2 | 1.3.1 | MIT | Infrastructure | Argon2id password hashing (ADR-0009). Pure managed code, no native binary. Verified against the RFC 9106 test vector. |
| Konscious.Security.Cryptography.Blake2 | 1.1.1 (transitive) | MIT | Infrastructure | BLAKE2b, used inside Argon2 |
| NetTopologySuite | 2.6.0 | BSD-3-Clause | Infrastructure | Geometry model and validity checks for GIS import (ADR-0010). Managed code only. Keep its copyright notice in the installer's third-party notices. |
| NetTopologySuite.IO.GeoJSON4STJ | 4.0.0 | BSD-3-Clause | Infrastructure | GeoJSON reader on System.Text.Json |
| NetTopologySuite.Features | 2.1.0 (transitive) | BSD-3-Clause | Infrastructure | Feature and attribute types used by the GeoJSON reader |

## Bundled fonts

| Font | Version | License | Used by | Notes |
|---|---|---|---|---|
| IBM Plex Sans (Regular, Medium, SemiBold) | 3.006 | SIL Open Font License 1.1 | Desktop | Interface text in the owner's design of 2026-12-15. Embedded as WPF resources from `src/TrigunAeroOS.Desktop/Fonts`, with the licence text in `Fonts/OFL.txt`. The OFL allows bundling with any software; the font may not be sold on its own and a modified copy may not use the reserved name "Plex". |
| IBM Plex Mono (Regular, Medium, SemiBold) | 2.3 | SIL Open Font License 1.1 | Desktop | Telemetry numbers (tabular figures). Same terms and licence file. |

## Test-only dependencies (not redistributed)

| Package | Version | License |
|---|---|---|
| Microsoft.NET.Test.Sdk | 18.12.0 | MIT |
| xunit | 2.9.3 | Apache-2.0 |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 |
| coverlet.collector | 10.1.1 | MIT |
| Microsoft.Extensions.TimeProvider.Testing | 10.11.1 | MIT |

## Planned dependencies needing review before use

| Dependency | Phase | Concern |
|---|---|---|
| GDAL/OGR | later | MIT/X core, but native builds pull in drivers with other licenses (some GPL/LGPL). Needs a build-specific review. |
| Mapsui | 6 | MIT. Tile sources have their own terms of use. |
| FFmpeg | 5 | LGPL or GPL depending on build flags; codec patents. Legal review required before shipping. |
| FlaUI | 6 | MIT. |
| BenchmarkDotNet | 8 | MIT. |
| Installer tooling (MSIX or WiX) | 9 | WiX is MS-RL; check obligations. |
