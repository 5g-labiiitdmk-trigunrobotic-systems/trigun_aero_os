# Compatibility

What Trigun AeroOS can connect to and read today (VEH-007). Anything not listed is not supported.

## Telemetry sources

| Source | Protocol | Status | Notes |
|---|---|---|---|
| Built-in simulator | [trigun-sim/1](formats/trigun-sim-v1.md) | Supported (testing) | Scenarios `SampleVehicle`, `FaultInjection` and `Controllable` (flown with the Mission Control buttons or a gamepad, ADR-0017). No real vehicle is involved. |
| Replay of a `.tsim` file | trigun-sim/1 | Supported (testing) | Files must be inside the managed `Flights` folder. Receive-only. |
| Serial / USB telemetry radio | MAVLink 1 and 2 (`mavlink/2`) | Supported, **receive-only** (ADR-0017) | COM port, 8N1, 9,600–921,600 baud (57,600 for SiK radios). |
| UDP | MAVLink 1 and 2 | Supported, **receive-only** (ADR-0017) | Listens on a port (default 14550), for SITL, companion computers and network radios. |
| ArduPilot (Copter, Plane, Rover) | MAVLink | Read-only, tested with pymavlink packets | Set the stream rates (`SRn_*` or `MAVn_*`) once, or only heartbeats arrive. |
| PX4 | MAVLink | Read-only, tested with pymavlink packets | Streams by default. |
| TCP links, DJI and other non-MAVLink vehicles | none | **Not supported** | |

MAVLink messages read: HEARTBEAT, SYS_STATUS (battery voltage and remaining), ATTITUDE, GLOBAL_POSITION_INT, VFR_HUD. Others are skipped. Signed MAVLink 2 frames are read but their signature is not checked.

No source can send anything to a vehicle: the serial and UDP links only read, and an architecture test checks that they never write. The flight-control buttons and the gamepad act on the built-in controllable simulator only.

## Map backgrounds

| Layer | Source | Status | Notes |
|---|---|---|---|
| Plain | Built in | Supported | Needs no internet. |
| Street | OpenStreetMap tiles (XYZ, any https tile server by setting) | Supported (ADR-0018) | Cached on disk; areas viewed before work offline. Bulk download of areas is not offered on OpenStreetMap's server. |
| Satellite, terrain | none | **Not supported** | Needs a provider account and key. |

## Mission files

| Format | Import | Export |
|---|---|---|
| [Trigun mission v1](formats/mission-v1.md) (`.trigun-mission.json`) | Yes | Yes |
| Any other ground station's format | No | No |

## Map data

| Format | Status |
|---|---|
| GeoJSON (RFC 7946, WGS 84 longitude/latitude), `.geojson` or `.json` | Import supported |
| GeoJSON declaring another CRS | Refused; reproject to WGS 84 first |
| GeoTIFF, Shapefile, GeoPackage | Recognised and refused until a GDAL build passes licence review |
| Map tiles / basemaps | Not yet (map view is Phase 6) |

## Flight data exports (Phase 5)

| Format | Export | Import |
|---|---|---|
| [trigun-flight/1](formats/trigun-flight-v1.md) (`.trigun-flight.jsonl`), lossless | Yes | Read back in tests only; no import into the database yet |
| [Flight CSV v1](formats/flight-csv-v1.md) (`.csv`) | Yes | No |
| Logs from autopilots or other ground stations | No | No |

Each export has a `.sha256` file that any SHA-256 tool can check.

## Video sources (Phase 5)

| Source | Status | Notes |
|---|---|---|
| Built-in test pattern (64×48 greyscale, 25 fps) | Supported (testing) | Used to test frame handling, stalls, decode errors and reconnects |
| RTSP, UDP/RTP, USB cameras, any codec (H.264, H.265, MJPEG) | **Not supported** | Waits for the owner to choose sources (ADR-0006 item 7) and for a licence review of a decoder |
| Video recording | **Not supported** | Refused for every provider until an encoder is approved |

Video is receive-only. There is no camera, gimbal or payload control.
