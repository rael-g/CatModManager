-- When a deployed link's file last changed, so unmount can tell a file that was edited through the
-- link from one that was merely deployed and left alone.
--
-- The identity column answers "which file", and a write that truncates in place keeps the inode:
-- the destination answers exactly what it answered at deploy time while its contents are now
-- something else. Deployment is by hard link, so that write went into the stored mod as well, and
-- every profile using the mod carries it from then on.
--
-- Null for rows written before this column existed, and for a file whose change time could not be
-- read. Unmount treats null as "cannot tell" and says nothing, which is the behaviour these rows
-- already had.

ALTER TABLE hardlink_entries ADD COLUMN changed_at TEXT;
