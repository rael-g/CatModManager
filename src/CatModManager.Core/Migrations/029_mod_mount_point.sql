ALTER TABLE game_mods ADD COLUMN mount_point_id TEXT;

UPDATE game_mods
SET mount_point_id = (SELECT e.mount_point_id
                      FROM profile_entries e
                      WHERE e.game_mod_id = game_mods.id
                        AND e.mount_point_id <> ''
                      ORDER BY e.profile_id
                      LIMIT 1)
WHERE mod_root_path NOT IN (SELECT folder_path FROM overwrite_folders o
                            WHERE o.game_id = game_mods.game_id);
