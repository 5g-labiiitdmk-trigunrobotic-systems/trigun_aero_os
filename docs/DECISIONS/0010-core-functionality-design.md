# ADR-0010: Core functionality without a chosen vehicle protocol

- **Status:** Proposed (formats and limits model need owner confirmation; nothing here commands a vehicle)
- **Date:** 2026-12-05
- **Evidence labels:** Documented (blueprint sections 7, 11.2, 13.3, 19) / Proposed (formats, defaults below)

## Context

Phase 4 asks for vehicle profiles, transport abstractions, a simulator adapter, a protocol parser boundary, telemetry normalisation, mission data and validation, and basic GIS import. Its acceptance criteria are: parser fixtures pass, invalid data is rejected, and no hardware is needed for automated tests.

Several owner decisions are still open (ADR-0006): which vehicles (item 2), which protocols (3), GIS formats (5), and mission file formats (6). The blueprint also says not to invent limits, and that replay sources must never issue commands.

## Decision

1. **A project-defined test protocol, not a guessed real one.** Telemetry flows through `ITelemetryTransport` (bytes) → `ITelemetryDecoder` (frames to `TelemetrySample`) → `TelemetrySampleValidator` (ranges, timestamps) → `TelemetryState` (latest value with freshness). The only decoder is for **trigun-sim/1** ([format](../formats/trigun-sim-v1.md)), which is used by the simulator and by replay files. A real protocol is a new decoder behind the same boundary, added after the owner chooses one.
2. **Receive-only transports.** `ITelemetryTransport` has `OpenAsync`, `ReadAsync` and `DisposeAsync` and nothing else. An architecture test fails if a write or send member is added. Only Simulator and Replay transports exist; settings may not allow any other kind.
3. **Explicit connection states.** Disconnected, Connecting, Connected, Degraded, Disconnecting, Faulted, with a fixed transition table. Reconnects use exponential backoff with full jitter, capped (provisional default: 5 attempts, 0.5 s base, 30 s cap). A read timeout gives Degraded; three in a row count as a lost link. Configuration problems (unknown file, path outside the Flights folder) go straight to Faulted. An unexpected exception in a transport or decoder also ends in Faulted, never in a link that looks alive.
4. **Validity is per field.** Each field is Unknown, Valid, Stale or Invalid. Missing values are `null`, never zero. Staleness uses the monotonic clock, so a wall-clock change cannot make old data look fresh (provisional default: 2 s, configurable per field). A sample whose sender time is already older than the heartbeat staleness limit, or further than that limit in the future, is counted and dropped, so old data never arrives looking current. Replays skip this check because their times are historical by design. All of this resets on reconnect, so old data is never shown as current.
5. **Bounded, observable pipeline.** Each subscriber has a bounded queue (provisional: 1,024) that drops the oldest sample when full. Every drop, decode problem, invalid field, sequence gap, duplicate, timeout and reconnect is counted in `TelemetryDiagnostics`.
6. **Vehicle limits only from documents.** `VehicleLimits` (max altitude with its altitude reference, max speed, max waypoints, supported altitude references) are all optional, have no defaults, and require a source such as "Airframe manual rev C, 4.2". With no documented limits, validation says that the checks were skipped instead of passing silently.
7. **Layered mission validation; "ready" is derived.** Layers: syntax, coordinates, geometry, vehicle profile, policy, completeness, export round trip. Results are stored with a SHA-256 fingerprint of the mission's waypoints, vehicle and the vehicle's limits, plus a rule-set version. A mission is ready only while the latest result has no errors and both still match. Any edit, limit change, archive or rule change withdraws readiness. The policy layer always warns that no operational policy is configured, because none is approved.
8. **A native mission file format** ([mission-v1](../formats/mission-v1.md)), strict on import, with no vehicle commands.
9. **GeoJSON only for GIS.** Read with NetTopologySuite (BSD-3-Clause, managed code only). Only RFC 7946 WGS 84 data is accepted; any other declared CRS is refused with a message to reproject. Geometry is checked with `IsValidOp`, coordinates are range-checked, and size and feature counts are limited (provisional: 50 MB, 100,000 features). GeoTIFF, Shapefile and GeoPackage are recognised by their content and refused until a GDAL build has a licence review. Accepted files are copied into the managed `Maps` folder under a generated name and the copy's hash is checked.
10. **New permissions.** `ConnectTelemetrySources` (Operator, Administrator), `ViewMapLayers` (all roles), `ManageMapLayers` (Planner, Administrator). Added to the Proposed matrix in ADR-0009.

## Consequences

- Everything in Phase 4 runs and is tested with no hardware: the simulator includes a fault-injection mode that exercises every decode problem, invalid values, stale times and sequence gaps.
- Adding a real protocol needs a decoder, fixtures captured from real equipment, and a transport (serial or network). The connection manager, validation, state and UI-facing snapshot do not change.
- The mission format is ours, so files from other ground stations cannot be imported yet. Adding an importer for another format is a separate reader that produces the same `ParsedMission`.
- Reversal: the trigun-sim adapter and the GeoJSON inspector are internal classes behind interfaces, and can be removed without touching Application code.
