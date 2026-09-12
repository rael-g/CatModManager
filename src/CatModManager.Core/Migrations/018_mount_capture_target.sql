-- Where files captured out of a mount point go.
--
-- Resolved at mount time, from the mods folder, the profile name and the mount point id. A session
-- that adopts a mount it did not make has none of the three: it knows the folder and what is in it,
-- and a decision recorded as Capture arrives with nowhere to go.
--
-- Kept beside the owner rather than worked out again because the folder belongs to the profile that
-- was mounted, not to whichever one happens to be open when the mount is finally undone.

ALTER TABLE mounts ADD COLUMN capture_root   TEXT NOT NULL DEFAULT '';
ALTER TABLE mounts ADD COLUMN mount_point_id TEXT NOT NULL DEFAULT '';
