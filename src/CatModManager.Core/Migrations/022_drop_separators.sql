-- The row that was a heading rather than a mod.
--
-- It came in with the TOML profiles and nothing since has made one: no screen draws it, no command
-- creates it, and a list holding one shows a mod with a blank path. What it was for — seeing the
-- list divided by kind — the groups answer, and they answer it from the mod rather than from a
-- position, so an ordering cannot take the division apart.

DELETE FROM profile_entries WHERE separator_name IS NOT NULL;

ALTER TABLE profile_entries DROP COLUMN separator_name;
