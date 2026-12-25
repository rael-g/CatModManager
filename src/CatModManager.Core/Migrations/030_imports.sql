-- What is left of each import of a recipe. An import goes with its profile.

CREATE TABLE imports (
    id         INTEGER PRIMARY KEY AUTOINCREMENT,
    game_id    INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE,
    profile_id INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,
    preparing  INTEGER NOT NULL DEFAULT 1,
    captures   TEXT,
    mount_points TEXT
);

CREATE TABLE import_mods (
    import_id INTEGER NOT NULL REFERENCES imports(id) ON DELETE CASCADE,
    position  INTEGER NOT NULL,
    mod       TEXT    NOT NULL,
    folder    TEXT,
    done      INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (import_id, position)
);

ALTER TABLE downloads ADD COLUMN wants TEXT;
ALTER TABLE downloads ADD COLUMN hold INTEGER NOT NULL DEFAULT 0;
