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
