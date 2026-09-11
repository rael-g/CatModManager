-- Which mount point the captures in a folder came out of.
--
-- The folder is a mod like any other and deploys through the mod's own MountPointId, but the mod
-- row is built by scanning the mods folder, and a scan sees names and paths. The mount point is
-- known where the folder is filled, not where it is found, so it is written down here and read back
-- when the scan turns the folder into a row.
--
-- Keyed by path rather than by name: the name is shown to the user and the user may rename it.

CREATE TABLE IF NOT EXISTS overwrite_folders (
    game_id        INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE,
    folder_path    TEXT    NOT NULL,
    mount_point_id TEXT    NOT NULL,
    PRIMARY KEY (game_id, folder_path)
);
