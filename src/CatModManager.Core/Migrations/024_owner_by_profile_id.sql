-- A capture folder and a mount belong to a profile by its id. 0 means no owner was recorded.

ALTER TABLE overwrite_folders ADD COLUMN profile_id INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mounts ADD COLUMN profile_id INTEGER NOT NULL DEFAULT 0;

-- A folder goes to the profile that lists it, when exactly one does, whatever game it is of.
CREATE TEMP TABLE capture_listers AS
SELECT m.mod_root_path AS folder_path, MIN(e.profile_id) AS profile_id
  FROM profile_entries e
  JOIN game_mods m ON m.id = e.game_mod_id
 GROUP BY m.mod_root_path
HAVING COUNT(DISTINCT e.profile_id) = 1;

UPDATE overwrite_folders
   SET profile_id = COALESCE(
       (SELECT l.profile_id FROM capture_listers l WHERE l.folder_path = overwrite_folders.folder_path), 0);

DROP TABLE capture_listers;
