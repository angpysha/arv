-- Schema v1 (specs/001-foundation/data-model.md, docs/plan.md §4.1).
-- Applied by Migrator inside BEGIN IMMEDIATE; PRAGMA user_version is set by the migrator.
-- Existing migrations are never edited: add a new NNNN_<name>.sql instead.

CREATE TABLE review (
    id            INTEGER PRIMARY KEY,
    branch        TEXT    NOT NULL CHECK (branch <> ''),
    target_branch TEXT    NOT NULL CHECK (target_branch <> ''),
    kind          TEXT    NOT NULL DEFAULT 'code' CHECK (kind IN ('code', 'spec', 'plan', 'tasks')),
    feature       TEXT,
    status        TEXT    NOT NULL DEFAULT 'open' CHECK (status IN ('open', 'approved', 'closed')),
    created_at    TEXT    NOT NULL CHECK (created_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T*Z')
) STRICT;

CREATE UNIQUE INDEX ux_review_open_branch ON review (branch) WHERE status = 'open';

CREATE TABLE round (
    id           INTEGER PRIMARY KEY,
    review_id    INTEGER NOT NULL REFERENCES review (id),
    number       INTEGER NOT NULL CHECK (number >= 1),
    base_sha     TEXT    NOT NULL,
    head_sha     TEXT    NOT NULL,
    tree_hash    TEXT    NOT NULL,
    summary      TEXT    NOT NULL,
    verdict      TEXT    NOT NULL DEFAULT 'pending' CHECK (verdict IN ('pending', 'approved', 'changes_requested')),
    verdict_note TEXT,
    created_at   TEXT    NOT NULL CHECK (created_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T*Z'),
    UNIQUE (review_id, number),
    UNIQUE (id, review_id)
) STRICT;

CREATE TABLE thread (
    id         INTEGER PRIMARY KEY,
    review_id  INTEGER NOT NULL REFERENCES review (id),
    round_id   INTEGER NOT NULL,
    file       TEXT    NOT NULL CHECK (file <> ''),
    side       TEXT    NOT NULL CHECK (side IN ('old', 'new')),
    line_start INTEGER NOT NULL CHECK (line_start >= 1),
    line_end   INTEGER NOT NULL,
    type       TEXT    NOT NULL CHECK (type IN ('blocking', 'suggestion', 'question', 'nit')),
    status     TEXT    NOT NULL DEFAULT 'open' CHECK (status IN ('open', 'resolved')),
    is_lesson  INTEGER NOT NULL DEFAULT 0 CHECK (is_lesson IN (0, 1)),
    CHECK (line_end >= line_start),
    FOREIGN KEY (round_id, review_id) REFERENCES round (id, review_id)
) STRICT;

CREATE INDEX ix_thread_review ON thread (review_id, status);
CREATE INDEX ix_thread_round ON thread (round_id);

CREATE TABLE comment (
    id         INTEGER PRIMARY KEY,
    thread_id  INTEGER NOT NULL REFERENCES thread (id),
    round_id   INTEGER NOT NULL REFERENCES round (id),
    author     TEXT    NOT NULL CHECK (author IN ('human', 'agent')),
    body       TEXT    NOT NULL CHECK (body <> ''),
    created_at TEXT    NOT NULL CHECK (created_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T*Z')
) STRICT;

CREATE INDEX ix_comment_thread ON comment (thread_id, id);
