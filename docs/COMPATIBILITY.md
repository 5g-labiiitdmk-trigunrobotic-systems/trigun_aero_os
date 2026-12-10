# Compatibility

What Trigun AeroOS can connect to and read today (VEH-007). Anything not listed is not supported.

## Telemetry sources

| Source | Protocol | Status | Notes |
|---|---|---|---|
| Built-in simulator | [trigun-sim/1](formats/trigun-sim-v1.md) | Supported (testing) | Scenarios `SampleVehicle` and `FaultInjection`. No real vehicle is involved. |
| Replay of a `.tsim` file | trigun-sim/1 | Supported (testing) | Files must be inside the managed `Flights` folder. Receive-only. |
| Serial, UDP or TCP links | none | **Not supported** | Waits for the owner to choose vehicle families and protocols (ADR-0006 items 2 and 3). |
| Any real vehicle or autopilot | none | **Not supported** | No real protocol adapter exists yet. Fixtures from real equipment are needed before one is added. |

No source can send anything to a vehicle. There is no command path in this build.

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
