# trigun-sim/1 telemetry format

- **Status:** Defined by this project for testing (Phase 4). Not a vehicle protocol.
- **Used by:** the built-in simulator and `.tsim` replay files.
- **Decoder:** `src/TrigunAeroOS.Infrastructure/Telemetry/TrigunSim/TrigunSimDecoder.cs`
- **Independent encoder for fixtures:** `tests/TrigunAeroOS.Infrastructure.Tests/Fixtures/tools/make_trigun_sim_fixtures.py`

No vehicle or autopilot speaks this format. It exists so the whole telemetry pipeline (framing, checksums, size limits, parsing, units, freshness) can be built and tested without hardware while the owner chooses real protocols (ADR-0006 items 2 and 3). A real protocol will get its own adapter behind the same `ITelemetryDecoder` boundary.

## Frame

All multi-byte integers are little-endian.

| Offset | Size | Field | Notes |
|---|---|---|---|
| 0 | 1 | Sync 1 | `0xA5` |
| 1 | 1 | Sync 2 | `0x5A` |
| 2 | 1 | Version | `1`. Any other value is reported as `UnsupportedVersion` and skipped. |
| 3 | 1 | Message type | See below. Unknown types are reported as `UnsupportedMessage` and skipped. |
| 4 | 2 | Sequence | u16, wraps from 65535 to 0 |
| 6 | 1 | Payload length | 0 to 64. Larger is reported as `Oversized`. |
| 7 | n | Payload | |
| 7+n | 2 | CRC | CRC-16/CCITT-FALSE (poly `0x1021`, init `0xFFFF`, no reflection, no final XOR) over bytes 2 to 6+n |

Maximum frame size is 73 bytes.

**Resynchronisation.** After a bad checksum or an oversized length the decoder skips only the two sync bytes and searches again, because a corrupt length can hide a good frame inside. Bytes that do not start a frame are counted as `SkippedBytes`. The decoder always makes progress, never throws on any input (tested with random bytes), and never allocates per byte.

## Messages

Every payload starts with a 9-byte prefix: system id (u8) and sender time in Unix milliseconds (i64).

| Type | Name | Payload after the prefix | Units on the wire → application units |
|---|---|---|---|
| `0x01` | Heartbeat | nothing | |
| `0x02` | Position | lat i32, lon i32, alt MSL i32, alt relative i32 | degrees × 10⁷ → degrees; millimetres → metres |
| `0x03` | Motion | ground speed u16, heading u16, roll i16, pitch i16 | cm/s → m/s; centidegrees → degrees |
| `0x04` | Battery | voltage u16, remaining u8 | millivolts → volts; percent |

A payload shorter or longer than its type needs is reported as `Malformed`.

**Not available.** A field the sender does not have is sent as a marker, never as zero: `int.MinValue` for i32, `0xFFFF` for u16, `short.MinValue` for i16, `0xFF` for u8. The decoder turns markers into `null`. Latitude and longitude must both be present or both be missing.

## After decoding

The decoder only converts units. Range checks happen next, in `TelemetrySampleValidator`: latitude ±90, longitude ±180, altitude MSL −1,000 to 100,000 m, ground speed 0 to 1,000 m/s, heading 0 to 360°, roll ±180°, pitch ±90°, voltage 0 to 1,000 V, remaining 0 to 100 %. These are physical or definitional bounds, not flight limits. A bad field is marked Invalid; the other fields of the same message are still used.

## Replay files (`.tsim`)

A `.tsim` file is a raw trigun-sim/1 byte stream with no header. Replay opens files only by plain name inside the managed `Flights` folder (no paths, no `..`), up to 512 MB. Replayed sender times are historical, so they are kept but not used to judge freshness.

## Test fixtures

`Fixtures/trigun-sim-v1/*.hex` hold byte streams and `*.expected.json` the decoded result. They are produced by the Python encoder, which is written separately from the C# code, so a mistake in one shows up as a mismatch with the other. Regenerate with `python3 make_trigun_sim_fixtures.py` from the `tools` folder.
