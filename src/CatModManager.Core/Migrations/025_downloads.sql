-- The download list of every game. A file is one item per game, source and reference.
-- A grant has no column: it is never written to disk.

CREATE TABLE downloads (
    id        INTEGER PRIMARY KEY AUTOINCREMENT,
    game_id   INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE,
    position  INTEGER NOT NULL,
    source    TEXT    NOT NULL,
    reference TEXT    NOT NULL,
    name      TEXT    NOT NULL DEFAULT '',
    version   TEXT,
    mod_group TEXT,
    file_path TEXT    NOT NULL DEFAULT '',
    state     TEXT    NOT NULL,
    message   TEXT,
    fomod     TEXT,
    added_at  TEXT    NOT NULL,
    UNIQUE (game_id, source, reference)
);
