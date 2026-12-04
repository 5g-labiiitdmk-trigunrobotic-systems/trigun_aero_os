-- Trigun AeroOS schema, version 2 (Phase 3): sign-in credentials and sessions.
-- Credentials live in their own table so code that reads user profiles never loads password
-- hashes (least privilege). Only the encoded Argon2id hash is stored, never a password.

CREATE TABLE user_credentials (
    user_id                  TEXT    NOT NULL PRIMARY KEY REFERENCES users (id) ON DELETE RESTRICT,
    password_hash            TEXT    NOT NULL CHECK (substr(password_hash, 1, 1) = '$' AND length(password_hash) <= 512),
    password_changed_at_utc  TEXT    NOT NULL CHECK (password_changed_at_utc LIKE '____-__-__T__:__:__._______Z'),
    must_change_password     INTEGER NOT NULL CHECK (must_change_password IN (0, 1)),
    failed_attempts          INTEGER NOT NULL CHECK (failed_attempts >= 0),
    locked_until_utc         TEXT        NULL CHECK (locked_until_utc IS NULL OR locked_until_utc LIKE '____-__-__T__:__:__._______Z')
) STRICT;

CREATE TABLE user_sessions (
    id                      TEXT    NOT NULL PRIMARY KEY CHECK (length(id) = 36),
    user_id                 TEXT    NOT NULL REFERENCES users (id) ON DELETE RESTRICT,
    created_at_utc          TEXT    NOT NULL CHECK (created_at_utc LIKE '____-__-__T__:__:__._______Z'),
    last_activity_utc       TEXT    NOT NULL CHECK (last_activity_utc LIKE '____-__-__T__:__:__._______Z'),
    absolute_expiry_utc     TEXT    NOT NULL CHECK (absolute_expiry_utc LIKE '____-__-__T__:__:__._______Z'),
    idle_timeout_seconds    INTEGER NOT NULL CHECK (idle_timeout_seconds > 0),
    is_locked               INTEGER NOT NULL CHECK (is_locked IN (0, 1)),
    ended_at_utc            TEXT        NULL CHECK (ended_at_utc IS NULL OR ended_at_utc LIKE '____-__-__T__:__:__._______Z'),
    end_reason              TEXT    NOT NULL CHECK (end_reason IN ('None', 'SignedOut', 'IdleTimeout', 'AbsoluteTimeout', 'Revoked', 'ApplicationClosed')),
    CHECK ((ended_at_utc IS NULL) = (end_reason = 'None')),
    CHECK (absolute_expiry_utc > created_at_utc)
) STRICT;

-- Open sessions are looked up on every permission check and at startup.
CREATE INDEX ix_user_sessions_open ON user_sessions (user_id) WHERE ended_at_utc IS NULL;
