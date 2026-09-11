-- Which game and profile a mount was deployed for.
--
-- A mount now outlives the session that made it, so the session that finds it standing has to be
-- able to say whose it is. Without that, launching a second game while the first is mounted runs it
-- against the first one's files: the app can see that something is mounted and not that it is the
-- wrong thing.
--
-- The profile is kept by name rather than by id because the name is what the question shows, and a
-- mount left by a profile since renamed should still say what it said when it was made.

ALTER TABLE mounts ADD COLUMN game_id      INTEGER NOT NULL DEFAULT 0;
ALTER TABLE mounts ADD COLUMN profile_name TEXT    NOT NULL DEFAULT '';
