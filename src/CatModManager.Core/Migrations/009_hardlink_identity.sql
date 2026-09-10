-- Which file a deployed link actually was, so unmount can tell it apart from whatever may have
-- taken its place during the session.
--
-- Without it, unmount deletes whatever sits at the destination path and restores the backup over
-- it: a platform update applied while the mods were mounted is undone, and a file a tool wrote by
-- replacing a mod file is destroyed, both in silence.
--
-- Null for rows written before this column existed. Unmount treats null as "cannot tell" and keeps
-- the old behaviour, which is the only safe reading of a link whose identity was never recorded.

ALTER TABLE hardlink_entries ADD COLUMN identity TEXT;
