-- The flag that said a mod was still packed.
--
-- A mod is a folder. An archive is something to install, and the mount has no path that serves one
-- straight out of a package — so nothing reads or writes this, and a column in the schema is a
-- claim that something does.

ALTER TABLE game_mods DROP COLUMN is_archive;
