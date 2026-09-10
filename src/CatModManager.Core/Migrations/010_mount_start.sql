-- When a mount began.
--
-- Unmount can say what CMM deployed, because hardlink_entries lists it. It cannot say what turned
-- up next to it during the session — the caches, logs and dumps that mods and their tools leave in
-- the game folder — without a moment to compare against.
--
-- A row per mount point rather than a column per entry: one mount deploys tens of thousands of
-- files and they all began at the same instant.

CREATE TABLE IF NOT EXISTS mounts (
    mount_point TEXT PRIMARY KEY,
    started_at  TEXT NOT NULL
);
