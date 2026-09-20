-- The groups a mod belongs to beyond its main one.
--
-- The main group stays in game_mods.category: every mod has exactly one, it is what the list sorts
-- and sections by, and it is already filled in for every row. This table holds only the rest, so a
-- mod with no extra groups has no row here.
--
-- NOCASE because "Armor" and "armor" are the user typing the same group twice, not two groups.

CREATE TABLE game_mod_groups (
    game_mod_id INTEGER NOT NULL REFERENCES game_mods(id) ON DELETE CASCADE,
    name        TEXT    NOT NULL COLLATE NOCASE,
    PRIMARY KEY (game_mod_id, name)
) WITHOUT ROWID;

CREATE INDEX idx_game_mod_groups_name ON game_mod_groups(name);
