-- Schema v2 (specs/002-review-core/data-model.md "Міграція 0002", OQ-5).
-- Applied by Migrator inside BEGIN IMMEDIATE; PRAGMA user_version is set by the migrator.
-- Existing migrations are never edited: add a new NNNN_<name>.sql instead.

CREATE TABLE meta (
    key   TEXT PRIMARY KEY CHECK (key <> ''),
    value TEXT NOT NULL
) STRICT;

-- Generated exactly once, when the database moves from v1 to v2; read as ArvStore.StoreKey.
INSERT INTO meta (key, value) VALUES ('store_key', lower(hex(randomblob(6))));
