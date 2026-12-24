-- The names of the files a mount point held before anything was deployed into it, as a JSON array of
-- paths relative to it. NULL means they were not recorded.

ALTER TABLE mounts ADD COLUMN existing_files TEXT;
