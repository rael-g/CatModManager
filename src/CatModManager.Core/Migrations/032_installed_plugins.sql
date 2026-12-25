-- The table of 001 was about plugin DLLs copied into the data folder of the plugin, which are no
-- longer read.
DROP TABLE IF EXISTS installed_plugins;

CREATE TABLE installed_plugins (
    id             TEXT    PRIMARY KEY COLLATE NOCASE,
    version        TEXT    NOT NULL,
    proven         TEXT,
    owners         TEXT,
    off            INTEGER NOT NULL DEFAULT 0,
    removal        INTEGER NOT NULL DEFAULT 0,
    put_back       INTEGER NOT NULL DEFAULT 0,
    died           TEXT,
    failed_version TEXT,
    failed_reason  TEXT
);

CREATE TABLE plugin_installing (
    id      TEXT PRIMARY KEY COLLATE NOCASE,
    version TEXT NOT NULL
);

CREATE TABLE plugin_loading (
    id      TEXT PRIMARY KEY COLLATE NOCASE,
    version TEXT NOT NULL
);

CREATE TABLE mounted_plugins (
    one     INTEGER PRIMARY KEY CHECK (one = 1),
    plugins TEXT    NOT NULL
);

CREATE TABLE plugin_data_copies (
    plugin_id  TEXT    NOT NULL COLLATE NOCASE,
    profile_id INTEGER NOT NULL,
    key        TEXT    NOT NULL,
    value      TEXT    NOT NULL,
    PRIMARY KEY (plugin_id, profile_id, key)
);
