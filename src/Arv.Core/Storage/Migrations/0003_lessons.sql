-- Schema v3 (specs/007-lessons/data-model.md "Міграція 0003", docs/plan.md §4.1).
-- Applied by Migrator inside BEGIN IMMEDIATE; PRAGMA user_version is set by the migrator.
-- Existing migrations are never edited: add a new NNNN_<name>.sql instead.

CREATE TABLE lesson_proposal (
    id             INTEGER PRIMARY KEY,
    thread_id      INTEGER NOT NULL REFERENCES thread (id),
    round_id       INTEGER NOT NULL REFERENCES round (id),
    author         TEXT    NOT NULL CHECK (author IN ('human', 'agent')),
    kind           TEXT    NOT NULL CHECK (kind IN ('new', 'repeat')),
    title          TEXT,
    body           TEXT,
    repeats        TEXT,
    status         TEXT    NOT NULL DEFAULT 'pending'
                   CHECK (status IN ('pending', 'approved', 'rejected', 'superseded', 'withdrawn')),
    note           TEXT,
    approved_title TEXT,
    approved_body  TEXT,
    lesson         TEXT,
    created_at     TEXT    NOT NULL CHECK (created_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T*Z'),
    decided_at     TEXT    CHECK (decided_at IS NULL OR decided_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T*Z'),
    CHECK ((kind = 'new' AND title IS NOT NULL AND title <> '' AND body IS NOT NULL AND body <> '' AND repeats IS NULL)
        OR (kind = 'repeat' AND repeats IS NOT NULL AND repeats <> '' AND title IS NULL AND body IS NULL)),
    CHECK ((status = 'approved') = (lesson IS NOT NULL)),
    CHECK (status <> 'rejected' OR (note IS NOT NULL AND note <> '')),
    CHECK ((status = 'pending') = (decided_at IS NULL)),
    CHECK ((kind = 'new' AND status = 'approved') OR (approved_title IS NULL AND approved_body IS NULL)),
    CHECK (NOT (kind = 'new' AND status = 'approved') OR (approved_title IS NOT NULL AND approved_body IS NOT NULL))
) STRICT;

-- At most one pending and one approved proposal per thread (FR-001).
CREATE UNIQUE INDEX ux_lesson_proposal_pending ON lesson_proposal (thread_id) WHERE status = 'pending';
CREATE UNIQUE INDEX ux_lesson_proposal_approved ON lesson_proposal (thread_id) WHERE status = 'approved';
CREATE INDEX ix_lesson_proposal_thread ON lesson_proposal (thread_id, id);
