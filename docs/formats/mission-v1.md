# Mission file format, version 1

- **Status:** Proposed native format (ADR-0006 item 6, ADR-0010). Planning data only.
- **Extension:** `.trigun-mission.json`
- **Reader and writer:** `src/TrigunAeroOS.Application/Missions/MissionFileFormat.cs`
- **Schema type:** `src/TrigunAeroOS.Contracts/Missions/MissionDocumentV1.cs`

A mission file holds a route for review and exchange between Trigun AeroOS installations. It contains no vehicle commands and nothing in the application sends it to a vehicle.

## Example

```json
{
  "format": "trigun-mission",
  "formatVersion": 1,
  "name": "Survey A",
  "vehicleName": "Quad 1",
  "exportedAtUtc": "2026-12-05T09:00:00+00:00",
  "waypoints": [
    { "sequence": 0, "latitude": 10.0, "longitude": 20.0, "altitudeMeters": 50, "altitudeReference": "RelativeToHome", "speedMetersPerSecond": 10 },
    { "sequence": 1, "latitude": 10.001, "longitude": 20.0 }
  ]
}
```

## Fields

| Field | Required | Rules |
|---|---|---|
| `format` | yes | Exactly `trigun-mission` |
| `formatVersion` | yes | `1`. Other versions are refused with a message naming the version. |
| `name` | yes | 1 to 128 characters |
| `vehicleName` | no | For information only. On import the user chooses the vehicle profile. |
| `exportedAtUtc` | yes | ISO 8601 time |
| `waypoints[].sequence` | yes | Unique, and running 0, 1, 2 … without gaps |
| `waypoints[].latitude`, `longitude` | yes | Degrees, WGS 84, −90..90 and −180..180 |
| `waypoints[].altitudeMeters` | no | Needs `altitudeReference` |
| `waypoints[].altitudeReference` | with altitude | `RelativeToHome`, `AboveMeanSeaLevel` or `AboveTerrain` |
| `waypoints[].speedMetersPerSecond` | no | Positive |

## Strictness

The reader refuses, and lists every problem it found: unknown properties anywhere (so a misspelt or foreign field is never silently dropped), numbers written as strings, comments, trailing commas, nesting deeper than 16, files over 5 MB, and more than 10,000 waypoints. Nothing is stored unless the whole file is valid.

An import always creates a new Draft mission with no vehicle, so it is never "ready" until someone assigns a vehicle and validates it.

## Round trip

Validation layer 7 writes the mission to this format, reads it back, and compares. If they differ, validation reports `export.round_trip` as an error, so an exported file always reads back as the same mission.
