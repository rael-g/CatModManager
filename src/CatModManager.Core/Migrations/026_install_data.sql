-- How each mod of a game was installed, and the hashes of the packages already read.
-- No column holds an absolute path.

CREATE TABLE mod_install_data (
    game_mod_id    INTEGER NOT NULL REFERENCES game_mods(id) ON DELETE CASCADE,
    position       INTEGER NOT NULL,
    package_name   TEXT,
    package_size   INTEGER,
    package_sha256 TEXT,
    package_md5    TEXT,
    source         TEXT,
    reference      TEXT,
    result         TEXT,
    files          TEXT,
    installed_at   INTEGER,
    installer      TEXT,
    choices        TEXT,
    PRIMARY KEY (game_mod_id, position)
);

CREATE TABLE package_hashes (
    file_name TEXT    NOT NULL,
    size      INTEGER NOT NULL,
    modified  INTEGER NOT NULL,
    sha256    TEXT    NOT NULL,
    md5       TEXT    NOT NULL,
    PRIMARY KEY (file_name, size, modified)
);

ALTER TABLE downloads ADD COLUMN installer TEXT;
ALTER TABLE downloads ADD COLUMN choices TEXT;

UPDATE downloads SET installer = 'fomod', choices = fomod WHERE fomod IS NOT NULL;
