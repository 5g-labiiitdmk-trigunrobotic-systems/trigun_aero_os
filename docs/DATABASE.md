# Database

Trigun AeroOS keeps its structured data in one local SQLite file. Design decisions are in [ADR-0008](DECISIONS/0008-local-persistence-design.md); the data folder is in [ADR-0007](DECISIONS/0007-data-location-and-retention.md).

## Location

| Environment | Database file |
|---|---|
| Production | `%ProgramData%\TrigunAeroOS\Data\trigun-aeroos.db` |
| Development | `./data/Data/trigun-aeroos-dev.db` (under the working directory) |

Backups go to `Backups\` next to `Data\`, named `trigun-aeroos-<UTC time>-<reason>.db`.

## Schema (version 4)

Created by [`0001_initial_schema.sql`](../src/TrigunAeroOS.Infrastructure/Persistence/Migrations/0001_initial_schema.sql), [`0002_identity.sql`](../src/TrigunAeroOS.Infrastructure/Persistence/Migrations/0002_identity.sql) (Phase 3, sign-in) [`0003_core_data.sql`](../src/TrigunAeroOS.Infrastructure/Persistence/Migrations/0003_core_data.sql) (Phase 4, core data) and [`0004_flight_data.sql`](../src/TrigunAeroOS.Infrastructure/Persistence/Migrations/0004_flight_data.sql) (Phase 5, recorded flights, geofences and media).

```mermaid
erDiagram
    USERS ||--o{ MISSIONS : owns
    USERS ||--o{ FLIGHT_SESSIONS : operates
    USERS ||--o{ AUDIT_EVENTS : performs
    USERS ||--o| USER_CREDENTIALS : "signs in with"
    USERS ||--o{ USER_SESSIONS : opens
    VEHICLES ||--o{ MISSIONS : "targeted by"
    VEHICLES ||--o{ FLIGHT_SESSIONS : records
    MISSIONS ||--o{ WAYPOINTS : contains
    MISSIONS ||--o{ MISSION_VALIDATIONS : "checked by"
    USERS ||--o{ MAP_LAYERS : imports
    FLIGHT_SESSIONS ||--o{ TELEMETRY_RECORDS : holds
    FLIGHT_SESSIONS ||--o{ MEDIA_FILES : "has media"
    MISSIONS ||--o{ GEOFENCES : "bounded by"
```

| Table | Purpose | Key rules |
|---|---|---|
| `users` | Local accounts | Username unique ignoring case; role from a fixed list |
| `user_credentials` | One Argon2id password hash per user, plus failed-attempt count and lockout end | Hash must be an encoded PHC string (starts with `$`), never plain text; kept apart from `users` so profile reads never load hashes |
| `user_sessions` | Sign-in sessions | Idle timeout and absolute expiry fixed at start; end time and end reason set together; partial index on open sessions |
| `vehicles` | Vehicle profiles, with optional documented limits (Phase 4) | Name and type required. Limits are nullable with no defaults; a limit needs `limits_source`, and a max altitude needs its altitude reference |
| `missions` | Mission records | Owner must exist; status `Draft` or `Archived` |
| `waypoints` | Ordered mission points | Primary key `(mission_id, sequence_number)`; latitude/longitude ranges; altitude present only with a reference |
| `mission_validations` | Every validation run (MIS-007) | Issues as JSON; `is_valid` must equal `error_count = 0`; the content hash and rule-set version decide whether a mission is still ready |
| `map_layers` | Imported GIS files (metadata; the file is a copy in `Maps\`) | Stored file name has no path separators and is unique; SHA-256 kept to detect tampering; bounds within WGS 84 ranges |
| `flight_sessions` | Recording sessions | Status from the session state machine; end not before start. Since Phase 5 also `record_count` and `dropped_record_count` (updated at every checkpoint) and an optional `end_reason` |
| `telemetry_records` | Recorded telemetry, one row per sample (Phase 5) | Primary key `(session_id, record_index)`, index counting from 0; typed columns with range CHECKs; latitude and longitude both set or both null; `rejected_fields` lists fields that failed validation (their values are not stored). See ADR-0011 for why these are columns, not a JSON payload |
| `geofences` | Mission inclusion and exclusion zones (Phase 5) | Geometry must be valid JSON; CRS must be `EPSG:4326`; `version` starts at 1 and every edit bumps it (optimistic update) |
| `media_files` | Media attached to a session; the file stays in `Media\` (Phase 5) | Relative path must not start with `/`, contain `\` or `:`, or contain a `..` segment; unique; SHA-256 kept; a session with media cannot be deleted |
| `audit_events` | Append-only audit trail | Triggers refuse `UPDATE` and `DELETE`; details must be valid JSON up to 8 KB |
| `schema_migrations` | Applied migrations | Version, name, SHA-256 checksum, time |

All timestamps are UTC text in the form `2026-12-04T14:15:45.1234567Z`.

## Startup sequence

1. Validate settings. An invalid or escaping database path stops startup with a message naming the setting.
2. Create the data folders if missing.
3. If the database exists, run `PRAGMA integrity_check` and `PRAGMA foreign_key_check`. **If either fails, startup stops and the file is left untouched**, so it can be inspected or replaced from a backup.
4. Read the schema version and verify the checksum of every applied migration. A database from a newer build, or one whose migration history was edited, stops startup.
5. If migrations are pending on an existing database, take a backup first.
6. Apply pending migrations, each in its own transaction.
7. **Recovery scan (LOG-004):** any flight session still marked `Recording` cannot be live, because recording only happens inside a running application. Each is marked `Interrupted`, with its end time set to the discovery time, and a `flight_session.interrupted` audit event is written in the same transaction. Its records are then checked and the session becomes `Recovered` or `Corrupt` (Phase 5).

## Recovery behaviour

| Situation | What happens | What the operator does |
|---|---|---|
| App closed or crashed mid-transaction | SQLite rolls the transaction back on next open; committed data is kept (`synchronous = FULL`) | Nothing |
| App closed while recording | Session marked `Interrupted` at next start, then its records are checked: `Recovered` if the indexes have no gaps and reach the last checkpoint, otherwise `Corrupt`. Both are audited | Review the session; a `Corrupt` one shows a diagnostics warning |
| Disk full while recording | Recording stops, what was written is kept, session marked `Interrupted` with reason `storage_full` | Free space; the session can still be viewed and exported |
| Database file damaged | Startup stops with "failed its integrity check"; the file is not modified | Restore a backup |
| Database from a newer build | Startup stops; nothing is changed | Use the newer build |
| Migration fails | That migration's transaction rolls back; the pre-migration backup is in `Backups\` | Report the error; the backup holds the previous state |

## Backup and restore

- `IDatabaseMaintenance.BackupAsync` uses SQLite's online backup API, so it is consistent while the app runs, and integrity-checks the result.
- `RestoreAsync` verifies the backup (integrity check and a recognised schema history) before touching anything, backs up the current database as `…-pre-restore.db`, replaces the live database, then migrates it forward if the backup is older.
- There is no UI for these yet (UI is deferred). They are covered by `BackupRestoreTests`.
- From Phase 3, `DatabaseAdministrationService` wraps both behind the `BackupDatabase` and `RestoreDatabase` permissions. A restore ends every open session, because the restored accounts and roles may differ from the current ones.
