-- Trigun AeroOS schema, version 4 (Phase 5): recorded telemetry, recording progress, geofences,
-- media metadata, and an index for filtered audit queries.

-- Recording progress, stored at every checkpoint so a crash loses at most one batch.
ALTER TABLE flight_sessions ADD COLUMN record_count INTEGER NOT NULL DEFAULT 0 CHECK (record_count >= 0);
ALTER TABLE flight_sessions ADD COLUMN dropped_record_count INTEGER NOT NULL DEFAULT 0 CHECK (dropped_record_count >= 0);
ALTER TABLE flight_sessions ADD COLUMN end_reason TEXT NULL CHECK (end_reason IS NULL OR length(end_reason) BETWEEN 1 AND 64);

CREATE INDEX ix_sessions_vehicle_start ON flight_sessions (vehicle_id, started_at_utc);

-- Recorded telemetry (LOG-002). Values are typed columns rather than a JSON blob so that summaries
-- run in SQL and the database itself refuses out-of-range values. record_index runs 0, 1, 2 ... per
-- session; recovery checks for gaps. Only validated values are stored; rejected fields are listed.
CREATE TABLE telemetry_records (
    session_id            TEXT    NOT NULL REFERENCES flight_sessions (id) ON DELETE CASCADE,
    record_index          INTEGER NOT NULL CHECK (record_index >= 0),
    received_at_utc       TEXT    NOT NULL CHECK (received_at_utc LIKE '____-__-__T__:__:__._______Z'),
    source_timestamp_utc  TEXT        NULL CHECK (source_timestamp_utc IS NULL OR source_timestamp_utc LIKE '____-__-__T__:__:__._______Z'),
    source_sequence       INTEGER     NULL,
    protocol_id           TEXT    NOT NULL CHECK (length(protocol_id) BETWEEN 1 AND 64),
    source_id             TEXT        NULL CHECK (source_id IS NULL OR length(source_id) <= 64),
    is_heartbeat          INTEGER NOT NULL CHECK (is_heartbeat IN (0, 1)),
    latitude              REAL        NULL CHECK (latitude IS NULL OR latitude BETWEEN -90 AND 90),
    longitude             REAL        NULL CHECK (longitude IS NULL OR longitude BETWEEN -180 AND 180),
    altitude_msl_m        REAL        NULL,
    altitude_rel_m        REAL        NULL,
    ground_speed_mps      REAL        NULL CHECK (ground_speed_mps IS NULL OR ground_speed_mps >= 0),
    heading_deg           REAL        NULL CHECK (heading_deg IS NULL OR heading_deg BETWEEN 0 AND 360),
    roll_deg              REAL        NULL CHECK (roll_deg IS NULL OR roll_deg BETWEEN -180 AND 180),
    pitch_deg             REAL        NULL CHECK (pitch_deg IS NULL OR pitch_deg BETWEEN -90 AND 90),
    battery_v             REAL        NULL CHECK (battery_v IS NULL OR battery_v >= 0),
    battery_pct           REAL        NULL CHECK (battery_pct IS NULL OR battery_pct BETWEEN 0 AND 100),
    rejected_fields       TEXT    NOT NULL DEFAULT '' CHECK (length(rejected_fields) <= 256),
    PRIMARY KEY (session_id, record_index),
    CHECK ((latitude IS NULL) = (longitude IS NULL))
) STRICT;

CREATE INDEX ix_telemetry_session_time ON telemetry_records (session_id, received_at_utc);

-- Geofences (GEO-001, GEO-005). Geometry is GeoJSON-style coordinates in WGS 84 longitude/latitude.
CREATE TABLE geofences (
    id                  TEXT    NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    mission_id          TEXT    NOT NULL REFERENCES missions (id) ON DELETE CASCADE,
    name                TEXT    NOT NULL CHECK (length(trim(name)) BETWEEN 1 AND 128),
    zone_type           TEXT    NOT NULL CHECK (zone_type IN ('Inclusion', 'Exclusion')),
    geometry_json       TEXT    NOT NULL CHECK (json_valid(geometry_json) AND length(geometry_json) <= 4194304),
    geometry_crs        TEXT    NOT NULL CHECK (geometry_crs = 'EPSG:4326'),
    source              TEXT        NULL CHECK (source IS NULL OR length(trim(source)) BETWEEN 1 AND 256),
    version             INTEGER NOT NULL CHECK (version >= 1),
    created_by_user_id  TEXT    NOT NULL REFERENCES users (id) ON DELETE RESTRICT,
    created_at_utc      TEXT    NOT NULL CHECK (created_at_utc LIKE '____-__-__T__:__:__._______Z'),
    updated_at_utc      TEXT    NOT NULL CHECK (updated_at_utc LIKE '____-__-__T__:__:__._______Z'),
    CHECK (updated_at_utc >= created_at_utc)
) STRICT;

CREATE INDEX ix_geofences_mission ON geofences (mission_id);

-- Media linked to flight sessions (VID-004). Paths are relative to the Media folder and may not climb out.
CREATE TABLE media_files (
    id                     TEXT    NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    session_id             TEXT    NOT NULL REFERENCES flight_sessions (id) ON DELETE RESTRICT,
    media_type             TEXT    NOT NULL CHECK (media_type IN ('Video', 'Image')),
    relative_path          TEXT    NOT NULL UNIQUE CHECK (
                               length(relative_path) BETWEEN 1 AND 260
                               AND substr(relative_path, 1, 1) <> '/'
                               AND instr(relative_path, '\') = 0
                               AND instr(relative_path, ':') = 0
                               AND instr('/' || relative_path || '/', '/../') = 0),
    size_bytes             INTEGER NOT NULL CHECK (size_bytes >= 0),
    sha256                 TEXT    NOT NULL CHECK (length(sha256) = 64),
    registered_by_user_id  TEXT    NOT NULL REFERENCES users (id) ON DELETE RESTRICT,
    created_at_utc         TEXT    NOT NULL CHECK (created_at_utc LIKE '____-__-__T__:__:__._______Z')
) STRICT;

CREATE INDEX ix_media_session ON media_files (session_id);

CREATE INDEX ix_audit_type_time ON audit_events (event_type, occurred_at_utc);
