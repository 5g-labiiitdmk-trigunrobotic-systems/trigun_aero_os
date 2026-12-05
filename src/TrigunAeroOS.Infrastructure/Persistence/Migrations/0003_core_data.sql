-- Trigun AeroOS schema, version 3 (Phase 4): documented vehicle limits, mission validation
-- history, and imported map layer metadata.

-- Vehicle limits are all optional and have no defaults: the application never invents them.
-- A limit without a source document is refused.
ALTER TABLE vehicles ADD COLUMN max_altitude_m REAL NULL CHECK (max_altitude_m IS NULL OR max_altitude_m > 0);
ALTER TABLE vehicles ADD COLUMN max_altitude_reference TEXT NOT NULL DEFAULT 'None'
    CHECK (max_altitude_reference IN ('None', 'RelativeToHome', 'AboveMeanSeaLevel', 'AboveTerrain'));
ALTER TABLE vehicles ADD COLUMN max_speed_mps REAL NULL CHECK (max_speed_mps IS NULL OR max_speed_mps > 0);
ALTER TABLE vehicles ADD COLUMN max_waypoints INTEGER NULL CHECK (max_waypoints IS NULL OR max_waypoints BETWEEN 1 AND 10000);
ALTER TABLE vehicles ADD COLUMN altitude_references TEXT NOT NULL DEFAULT '' CHECK (length(altitude_references) <= 128);
ALTER TABLE vehicles ADD COLUMN limits_source TEXT NULL CHECK (limits_source IS NULL OR length(trim(limits_source)) BETWEEN 1 AND 256);

-- Every validation run is kept (MIS-007). "Ready" is derived from the latest row whose
-- content_hash still matches the mission (MIS-008); it is never stored as a status.
CREATE TABLE mission_validations (
    id                   INTEGER NOT NULL PRIMARY KEY,
    mission_id           TEXT    NOT NULL REFERENCES missions (id) ON DELETE CASCADE,
    content_hash         TEXT    NOT NULL CHECK (length(content_hash) = 64),
    rule_set_version     TEXT    NOT NULL CHECK (length(rule_set_version) BETWEEN 1 AND 64),
    is_valid             INTEGER NOT NULL CHECK (is_valid IN (0, 1)),
    error_count          INTEGER NOT NULL CHECK (error_count >= 0),
    warning_count        INTEGER NOT NULL CHECK (warning_count >= 0),
    issues_json          TEXT    NOT NULL CHECK (json_valid(issues_json) AND length(issues_json) <= 1048576),
    checked_at_utc       TEXT    NOT NULL CHECK (checked_at_utc LIKE '____-__-__T__:__:__._______Z'),
    validated_by_user_id TEXT    NOT NULL REFERENCES users (id) ON DELETE RESTRICT,
    CHECK (is_valid = (error_count = 0))
) STRICT;

CREATE INDEX ix_mission_validations_latest ON mission_validations (mission_id, id DESC);

-- Map layer metadata (GIS-004, GIS-006). The file itself is a copy inside the Maps folder.
CREATE TABLE map_layers (
    id                  TEXT    NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    name                TEXT    NOT NULL CHECK (length(trim(name)) BETWEEN 1 AND 128),
    format              TEXT    NOT NULL CHECK (format IN ('GeoJson')),
    crs                 TEXT    NOT NULL CHECK (length(crs) BETWEEN 1 AND 64),
    stored_file_name    TEXT    NOT NULL UNIQUE CHECK (length(stored_file_name) BETWEEN 1 AND 260 AND instr(stored_file_name, '/') = 0 AND instr(stored_file_name, '\') = 0),
    original_file_name  TEXT    NOT NULL CHECK (length(original_file_name) BETWEEN 1 AND 260),
    size_bytes          INTEGER NOT NULL CHECK (size_bytes >= 0),
    sha256              TEXT    NOT NULL CHECK (length(sha256) = 64),
    feature_count       INTEGER NOT NULL CHECK (feature_count >= 0),
    west                REAL        NULL CHECK (west IS NULL OR west BETWEEN -180 AND 180),
    south               REAL        NULL CHECK (south IS NULL OR south BETWEEN -90 AND 90),
    east                REAL        NULL CHECK (east IS NULL OR east BETWEEN -180 AND 180),
    north               REAL        NULL CHECK (north IS NULL OR north BETWEEN -90 AND 90),
    geometry_types      TEXT    NOT NULL CHECK (length(geometry_types) BETWEEN 1 AND 256),
    imported_by_user_id TEXT    NOT NULL REFERENCES users (id) ON DELETE RESTRICT,
    imported_at_utc     TEXT    NOT NULL CHECK (imported_at_utc LIKE '____-__-__T__:__:__._______Z'),
    CHECK ((west IS NULL) = (south IS NULL) AND (south IS NULL) = (east IS NULL) AND (east IS NULL) = (north IS NULL))
) STRICT;
