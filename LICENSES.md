# Third-party dependencies

Every dependency must be reviewed before it is added (blueprint section 18): license, commercial redistribution rights, native binary rules, maintenance status, pinned version and attribution notices.

The product's own license is not decided yet (see ADR-0006). Until it is, treat the code as proprietary, all rights reserved, and add only permissively licensed dependencies (MIT, Apache-2.0, BSD).

## Map data

The Street map shows OpenStreetMap tiles, downloaded at run time (not shipped with the app). OpenStreetMap data is © OpenStreetMap contributors, available under the Open Database Licence; the map must show "© OpenStreetMap contributors" with a link to https://www.openstreetmap.org/copyright, which every map does (ADR-0018). Use of the public tile server follows the OSMF tile usage policy.

## Runtime dependencies

| Package | Version | License | Used by | Notes |
|---|---|---|---|---|
| CommunityToolkit.Mvvm | 8.4.2 | MIT | Desktop | MVVM source generators |
| Microsoft.Extensions.Hosting | 10.0.15 | MIT | Desktop | Generic host, DI, logging |
| Microsoft.Extensions.Configuration (+ .Json) | 10.0.15 | MIT | Infrastructure | Layered configuration |
| Microsoft.Extensions.Options (+ .ConfigurationExtensions) | 10.0.15 | MIT | Application, Infrastructure | Settings binding and validation |
| Microsoft.Extensions.Logging.Abstractions | 10.0.15 | MIT | Application, Infrastructure | Logging interfaces |
| Microsoft.Data.Sqlite | 10.0.15 | MIT | Infrastructure | SQLite ADO.NET provider |
| System.IO.Ports (+ runtime.native.System.IO.Ports) | 10.0.15 | MIT | Infrastructure | Serial/USB telemetry radios, read only (ADR-0017). .NET Foundation package; no other new dependency (the gamepad uses Windows' own XInput) |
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

## Redistributed by the installer (Phase 9)

| Component | Version | License | Notes |
|---|---|---|---|
| .NET runtime and Windows Desktop runtime | 10.0 (from the SDK in `global.json`) | MIT | Bundled because releases are self-contained (ADR-0016). |

The installer puts `Licenses\THIRD-PARTY-NOTICES.txt` (source: `installer/THIRD-PARTY-NOTICES.txt`) beside the program, with the copyright lines and full licence texts for every redistributed package, and `Licenses\IBM-Plex-OFL.txt` for the fonts. Update that file whenever a runtime dependency is added.

## Build tools (not redistributed as code)

| Tool | Version | License | Notes |
|---|---|---|---|
| Inno Setup | 6.7.1 (CI, via Chocolatey) | Inno Setup License | Builds the installer. Its setup engine runs inside `setup.exe`, which may be distributed; Inno Setup's own copyright notices in it must stay as they are. The author asks commercial users (for-profit organisations with yearly revenue above USD 5,000) to buy a commercial licence, while saying it is not strictly required ([jrsoftware.org/isorder.php](https://jrsoftware.org/isorder.php)); the compiler prints "Non-commercial use only" without one. **Owner decision** (ADR-0016). Chosen over WiX v5+ (Open Source Maintenance Fee for revenue-earning users) and MSIX (will not install unsigned). |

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
