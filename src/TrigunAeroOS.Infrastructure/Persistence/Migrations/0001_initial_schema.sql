-- Trigun AeroOS schema, version 1 (Phase 2).
-- This is the project's own proposed schema (blueprint 8.2), not any other product's database.
-- Rules: STRICT tables, UTC timestamps as ISO 8601 text ending in 'Z' (sortable), ids as
-- lower-case GUID text, enums as names, and CHECK constraints that mirror the domain rules
-- so bad rows are refused even if they bypass the application.
-- Tables for geofences, map layers, telemetry, media and user sessions arrive with the
-- phases that need them, each in its own migration.

CREATE TABLE users (
    id              TEXT    NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    username        TEXT    NOT NULL CHECK (length(trim(username)) BETWEEN 1 AND 64),
    display_name    TEXT    NOT NULL CHECK (length(trim(display_name)) BETWEEN 1 AND 128),
    role            TEXT    NOT NULL CHECK (role IN ('Viewer', 'Analyst', 'Planner', 'Operator', 'Administrator')),
    is_active       INTEGER NOT NULL CHECK (is_active IN (0, 1)),
    created_at_utc  TEXT    NOT NULL CHECK (created_at_utc LIKE '____-__-__T__:__:__._______Z'),
    updated_at_utc  TEXT    NOT NULL CHECK (updated_at_utc LIKE '____-__-__T__:__:__._______Z')
) STRICT;

CREATE UNIQUE INDEX ux_users_username ON users (username COLLATE NOCASE);

CREATE TABLE vehicles (
    id               TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    name             TEXT NOT NULL CHECK (length(trim(name)) BETWEEN 1 AND 128),
    vehicle_type     TEXT NOT NULL CHECK (length(trim(vehicle_type)) BETWEEN 1 AND 64),
    protocol_profile TEXT     NULL CHECK (protocol_profile IS NULL OR length(trim(protocol_profile)) BETWEEN 1 AND 64),
    created_at_utc   TEXT NOT NULL CHECK (created_at_utc LIKE '____-__-__T__:__:__._______Z'),
    updated_at_utc   TEXT NOT NULL CHECK (updated_at_utc LIKE '____-__-__T__:__:__._______Z')
) STRICT;

CREATE TABLE missions (
    id              TEXT    NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    owner_user_id   TEXT    NOT NULL REFERENCES users (id) ON DELETE RESTRICT,
    vehicle_id      TEXT        NULL REFERENCES vehicles (id) ON DELETE RESTRICT,
    name            TEXT    NOT NULL CHECK (length(trim(name)) BETWEEN 1 AND 128),
    status          TEXT    NOT NULL CHECK (status IN ('Draft', 'Archived')),
    schema_version  INTEGER NOT NULL CHECK (schema_version >= 1),
    created_at_utc  TEXT    NOT NULL CHECK (created_at_utc LIKE '____-__-__T__:__:__._______Z'),
    updated_at_utc  TEXT    NOT NULL CHECK (updated_at_utc LIKE '____-__-__T__:__:__._______Z')
) STRICT;

CREATE INDEX ix_missions_status_updated ON missions (status, updated_at_utc);
CREATE INDEX ix_missions_owner ON missions (owner_user_id);
CREATE INDEX ix_missions_vehicle ON missions (vehicle_id);

-- The composite primary key makes each sequence number unique within its mission.
CREATE TABLE waypoints (
    mission_id          TEXT    NOT NULL REFERENCES missions (id) ON DELETE CASCADE,
    sequence_number     INTEGER NOT NULL CHECK (sequence_number >= 0),
    latitude            REAL    NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude           REAL    NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    altitude_m          REAL        NULL,
    altitude_reference  TEXT    NOT NULL CHECK (altitude_reference IN ('None', 'RelativeToHome', 'AboveMeanSeaLevel', 'AboveTerrain')),
    speed_mps           REAL        NULL CHECK (speed_mps IS NULL OR speed_mps >= 0),
    PRIMARY KEY (mission_id, sequence_number),
    CHECK ((altitude_m IS NULL) = (altitude_reference = 'None'))
) STRICT;

CREATE TABLE flight_sessions (
    id                TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    vehicle_id        TEXT NOT NULL REFERENCES vehicles (id) ON DELETE RESTRICT,
    operator_user_id  TEXT NOT NULL REFERENCES users (id) ON DELETE RESTRICT,
    source            TEXT NOT NULL CHECK (source IN ('Live', 'Simulator', 'Replay')),
    status            TEXT NOT NULL CHECK (status IN ('Recording', 'Completed', 'Interrupted', 'Corrupt', 'Recovered')),
    started_at_utc    TEXT NOT NULL CHECK (started_at_utc LIKE '____-__-__T__:__:__._______Z'),
    ended_at_utc      TEXT     NULL CHECK (ended_at_utc IS NULL OR ended_at_utc LIKE '____-__-__T__:__:__._______Z'),
    CHECK (ended_at_utc IS NULL OR ended_at_utc >= started_at_utc)
) STRICT;

CREATE INDEX ix_sessions_start ON flight_sessions (started_at_utc);
CREATE INDEX ix_sessions_status ON flight_sessions (status);

CREATE TABLE audit_events (
    id               TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    user_id          TEXT     NULL REFERENCES users (id) ON DELETE RESTRICT,
    event_type       TEXT NOT NULL CHECK (length(event_type) BETWEEN 1 AND 64),
    entity_type      TEXT     NULL CHECK (entity_type IS NULL OR length(entity_type) <= 64),
    entity_id        TEXT     NULL CHECK (entity_id IS NULL OR length(entity_id) <= 64),
    occurred_at_utc  TEXT NOT NULL CHECK (occurred_at_utc LIKE '____-__-__T__:__:__._______Z'),
    details_json     TEXT     NULL CHECK (details_json IS NULL OR (json_valid(details_json) AND length(details_json) <= 8192))
) STRICT;

CREATE INDEX ix_audit_time ON audit_events (occurred_at_utc);

-- Audit history is append-only (MIS-007, SEC-007). These triggers refuse edits and deletes
-- even from code that bypasses the repository.
CREATE TRIGGER tr_audit_events_no_update BEFORE UPDATE ON audit_events
BEGIN
    SELECT RAISE(ABORT, 'audit_events is append-only');
END;

CREATE TRIGGER tr_audit_events_no_delete BEFORE DELETE ON audit_events
BEGIN
    SELECT RAISE(ABORT, 'audit_events is append-only');
END;
