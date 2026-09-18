-- Which profile a capture folder belongs to.
--
-- The mods library is shared between profiles, so a scan finds every profile's capture folders and
-- cannot tell one from another. Without an owner the only rule available was "one no profile lists
-- is free to take", which two profiles of one game answer the same way: each adopts the other's, and
-- a mount then deploys the other profile's captured files over the game.
--
-- Null is a row written before this column existed. It is not owned by anyone, and the old rule is
-- what still applies to it.

ALTER TABLE overwrite_folders ADD COLUMN profile_id INTEGER;
