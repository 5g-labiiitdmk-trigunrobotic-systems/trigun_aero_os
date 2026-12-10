# ADR-0006: Provisional defaults for open owner decisions

- **Status:** **Proposed, awaiting owner approval.** Every item here is a placeholder that keeps work moving and is easy to reverse. None is a product decision.
- **Date:** 2026-12-04
- **Requirements:** blueprint section 20

## Context

Blueprint section 20 lists twelve decisions the owner must make and says not to guess them. Phase 1 needs none of them to be final, but the skeleton has to assume something for a few. This ADR states each assumption openly so it can be confirmed or changed.

## Provisional defaults

| # | Decision (section 20) | Provisional default | What it affects now | Needed by |
|---|---|---|---|---|
| 1 | Supported Windows versions | Windows 11 x64; Windows 10 22H2 x64 best effort. Whatever .NET 10 supports is the floor. | README prerequisites only | Phase 9 |
| 2 | Vehicle and flight-controller families | **None chosen.** Only the simulator and replay sources exist until the owner names one ([ADR-0010](0010-core-functionality-design.md)). | Simulator, replay, vehicle limits model | Before any real vehicle connection |
| 3 | Communication protocols and versions | **None chosen.** MAVLink is a plausible candidate (Assumption) but is not assumed in code. Phase 4 uses the project's own test format, [trigun-sim/1](../formats/trigun-sim-v1.md). | Parser boundary and fixtures | Before any real vehicle connection |
| 4 | Analysis/planning only, or any vehicle command capability | **Analysis and planning only.** No command path is built, matching the blueprint's guardrail. | Shell has no commands | Before any command work |
| 5 | GIS formats and CRS | Candidates from the blueprint (GeoTIFF, Shapefile, GeoJSON, GeoPackage); start with GeoJSON in EPSG:4326 because it needs no native code. Others are recognised and refused ([ADR-0010](0010-core-functionality-design.md)). | GIS import | Before adding GDAL |
| 6 | Mission import/export formats | Native JSON format [mission-v1](../formats/mission-v1.md) **Proposed** in Phase 4. No other formats. | Mission import and export | Owner to confirm, or name other formats |
| 7 | Camera/video in first release | **Out of first-release scope**; only the provider interface is planned. Phase 5 added that interface with a test-pattern provider and no codec ([ADR-0011](0011-flight-data-replay-geofences-video.md)). | Nothing | Phase 5 |
| 8 | Data retention and backup | See [ADR-0007](0007-data-location-and-retention.md): machine-wide `%ProgramData%\TrigunAeroOS`, nothing auto-deleted, logs kept 31 days. | Data folder, logs, backups | **Decided** (ADR-0007 accepted) |
| 9 | Account model and admin recovery | First run creates the first administrator; never a default password (IAM-007). Roles and permission matrix as in [ADR-0009](0009-authentication-and-authorization.md). Recovery: an elevated Windows administrator runs `TrigunAeroOS.AdminTool reset-admin-password`. | Phase 3 sign-in, sessions, user admin, AdminTool | **Proposed** in ADR-0009; owner to confirm matrix and recovery |
| 10 | Commercial distribution and licensing | Proprietary, all rights reserved; no LICENSE file; only permissive dependencies (MIT, Apache-2.0, BSD) until reviewed. | LICENSES.md policy | Before adding GDAL/FFmpeg |
| 11 | Reference PC and performance targets | **Not set.** Blueprint section 12 targets are recorded but not gated in CI. | Nothing | Phase 8 |
| 12 | Separate local service process | **No.** Single desktop process (ADR-0002). | Project structure | Revisit if video or device isolation needs it |

## Consequences

Work can proceed without locking in product choices. When the owner decides an item, record it in a new ADR that supersedes the relevant row, and update the code that depends on it.
