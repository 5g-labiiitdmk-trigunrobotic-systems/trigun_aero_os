# trigun-flight/1 native flight export

- **Status:** Defined by this project (Phase 5, ADR-0011). Proposed until the owner confirms it.
- **Writer:** `FlightExportService` with `FlightFileFormat.NativeHeaderLine` and `NativeRecordLine`.
- **Reader:** `FlightFileFormat.ReadNative`, used by the round-trip tests.
- **File name:** `flight-<session id, 32 hex>-<export time yyyyMMddTHHmmssZ>.trigun-flight.jsonl`, written to `%ProgramData%\TrigunAeroOS\Flights\Exports`.

It is the lossless export of one flight session, meant for archiving and for reading back into Trigun AeroOS. It holds recorded telemetry only. There are no commands and no mission actions in it.

## Layout

UTF-8 without a byte-order mark, one JSON object per line, lines end with `\n` (JSON Lines).

1. **Line 1: header.**
2. **Lines 2 onward: one record per line,** in record-index order starting at 0, with no gaps.

### Header

| Property | Type | Notes |
|---|---|---|
| `format` | string | Always `"trigun-flight"` |
| `formatVersion` | integer | Always `1`. Readers refuse other versions. |
| `sessionId` | GUID | |
| `vehicleId` | GUID | |
| `source` | string | `Live`, `Simulator` or `Replay` |
| `status` | string | `Completed`, `Interrupted`, `Recovered` or `Corrupt`. A session still recording cannot be exported. |
| `startedAtUtc`, `endedAtUtc` | ISO 8601 UTC | `endedAtUtc` is left out when unknown |
| `recordCount` | integer | Number of record lines that follow. A reader checks it. |
| `droppedRecordCount` | integer | Samples the recorder could not keep (queue overflow). Above 0 means the session has gaps. |
| `endReason` | string | Optional, for example `storage_full`, `write_failed`, `application_exit` |
| `exportedAtUtc` | ISO 8601 UTC | |

### Record

| Property | Type | Unit |
|---|---|---|
| `index` | integer | 0-based position in the session |
| `receivedAtUtc` | ISO 8601 UTC | Ground-station receive time |
| `sourceTimestampUtc` | ISO 8601 UTC | Sender time, when the sender gave one |
| `sequence` | integer | Sender sequence number, when given |
| `protocolId`, `sourceId` | string | For example `trigun-sim/1`, `1` |
| `heartbeat` | boolean | |
| `latitude`, `longitude` | number | Degrees, WGS 84. Both present or both absent. |
| `altitudeMslMeters`, `altitudeRelativeMeters` | number | Metres |
| `groundSpeedMetersPerSecond` | number | m/s |
| `headingDegrees`, `rollDegrees`, `pitchDegrees` | number | Degrees |
| `batteryVoltage` | number | Volts |
| `batteryRemainingPercent` | number | 0 to 100 |
| `rejectedFields` | array of strings | Fields that failed validation when received. Their values are absent, never stored. |

An absent property means "no value". It never means zero.

## Reading rules

- Unknown properties are refused (`UnmappedMemberHandling.Disallow`), so a misspelt field is an error and is never ignored.
- Numbers must be JSON numbers. Strings that look like numbers are refused.
- Indexes must count up from 0 with no gaps, and the count must match `recordCount`.

## Integrity

Each export has a sidecar named `<file>.sha256` in `sha256sum` format: 64 lower-case hex characters, two spaces, then the file name and `\n`. The hash is computed from the file as it is on disk after writing. `FlightExportService.VerifyAsync` recomputes it and reports `Verified`, `Mismatch`, `FileMissing`, `ChecksumFileMissing` or `ChecksumFileMalformed`. On Windows, `CertUtil -hashfile <file> SHA256` gives the same value.
