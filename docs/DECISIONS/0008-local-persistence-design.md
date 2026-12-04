# ADR-0008: Local persistence design

- **Status:** Accepted
- **Date:** 2026-12-04
- **Requirements:** blueprint 8, APP-005, APP-006, LOG-003, LOG-004, MIS-007, SEC-004, SEC-007

## Decision

| Concern | Choice | Why |
|---|---|---|
| Engine | SQLite through `Microsoft.Data.Sqlite` 10.0.15 | Blueprint choice; embedded, offline, single file |
| Data access | Hand-written, parameterized SQL; no ORM, no Dapper | Five small tables do not justify another dependency; every statement is visible in review and CA2100 stays an error |
| Table type | `STRICT` tables with `CHECK` constraints that mirror domain rules | The database refuses bad rows even from code that bypasses the domain |
| Ids | GUID as lower-case text | Matches the blueprint's `TEXT id` columns; can be created offline without coordination |
| Timestamps | UTC text, fixed format `yyyy-MM-ddTHH:mm:ss.fffffffZ` | Sorts correctly as text, readable, one format everywhere |
| Enums | Stored by name, checked by `CHECK (... IN (...))` | Readable in a database browser; renaming an enum member needs a migration, which is deliberate |
| Migrations | Forward-only, embedded `NNNN_name.sql` scripts, one transaction each, SHA-256 checksum recorded | Scripts cannot drift from the build; edited history and newer-than-build databases stop startup |
| Before migrating | Integrity check, then automatic backup of an existing database | Blueprint 15.3 "database migration backup"; never migrate a damaged file |
| Transactions | Unit of work = one connection + `BEGIN IMMEDIATE`; all repositories share it; dispose without commit rolls back | Application services own the boundary (blueprint 5.2), so a change and its audit event commit together |
| Durability | `journal_mode = WAL`, `synchronous = FULL`, `foreign_keys = ON`, 5 s busy timeout | Readers do not block the writer; committed records survive power loss |
| Audit | Append-only repository plus database triggers that refuse `UPDATE` and `DELETE` | Defence in depth for MIS-007 / SEC-007 |
| Errors | SQLite errors translated to `PersistenceException` with a `Kind` (Duplicate, MissingReference, NotFound, Busy, Corrupt) | Application code never depends on driver codes; messages carry no row data |
| Corrupt rows | Rows that fail domain validation on read raise `Corrupt` | Bad stored data is reported, not trusted |
| Backup/restore | SQLite online backup API, integrity-checked; restore verifies the backup first and backs up the current database before replacing it | Consistent copies while running; a restore can be undone |
| Paging | `PageRequest` with a hard cap of 500 rows | Blueprint 7.9; no unbounded result sets |

## Deviations from the blueprint ERD (8.2)

- `waypoints` uses `(mission_id, sequence_number)` as its primary key instead of a separate id, because waypoints are saved as an ordered set and this directly enforces "unique waypoint sequence per mission".
- `waypoints` has typed `altitude_reference` and `speed_mps` columns instead of `metadata_json` (MIS-003 asks for typed fields).
- `vehicles.configuration_json` is not added yet; typed fields will be added when vehicle families are chosen.
- `users.password_hash` is not added yet; credentials arrive with Phase 3 in their own migration.
- Geofences, map layers, telemetry records, media files and user sessions get their tables in the phases that use them.

## Consequences

Adding a column means a new migration file; existing scripts are never edited. Large telemetry volumes (Phase 5) may need batched inserts and a separate table design, which this structure allows.
