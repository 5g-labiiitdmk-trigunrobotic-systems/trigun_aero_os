# Flight CSV export, version 1

- **Status:** Defined by this project (Phase 5, ADR-0011). Proposed until the owner confirms it.
- **Writer and reader:** `FlightFileFormat.CsvLine` and `FlightFileFormat.ReadCsv`.
- **File name:** `flight-<session id>-<export time>.csv`, in `Flights\Exports`, with a `.sha256` sidecar as described in [trigun-flight-v1](trigun-flight-v1.md#integrity).

It is for spreadsheets and analysis tools. It holds the same records as the native export, but not the session header. Use the native format to archive a session.

## Layout

- UTF-8 without a byte-order mark, comma separated, lines end with `\n`.
- Line 1 is this header, exactly:

```
index,received_at_utc,source_timestamp_utc,source_sequence,protocol_id,source_id,is_heartbeat,latitude,longitude,altitude_msl_m,altitude_rel_m,ground_speed_mps,heading_deg,roll_deg,pitch_deg,battery_v,battery_pct,rejected_fields
```

- One row per record, in index order.
- An empty cell means "no value". It never means zero.
- Times use `yyyy-MM-ddTHH:mm:ss.fffffffZ` (UTC, 100 ns precision).
- Numbers use the invariant culture (a `.` decimal point) and round-trip exactly.
- `is_heartbeat` is `1` or `0`.
- `rejected_fields` lists field names separated by `;`, for example `Position;Heading`.

## Spreadsheet formula safety

A text cell that starts with `=`, `+`, `-`, `@`, a tab, a carriage return or `'` gets a leading `'`, so a spreadsheet shows it as text and does not run it as a formula. The reader removes that one `'`. Only text columns (`protocol_id`, `source_id`) can be affected. Numbers are written as numbers.

Text cells that contain a comma, a quote or a line break are quoted, with `""` for a quote, as in RFC 4180.
