-- Where the user says the Wine/Proton prefix is.
--
-- Detection covers Steam and nothing else: the prefix is found from the compatdata folder next to
-- the game's steamapps. GOG, Heroic, Lutris and a hand-rolled prefix have no such folder, and the
-- only override was WINEPREFIX, which is process-wide — two games in different prefixes cannot both
-- be answered by one variable.
--
-- Empty means "use what was detected", which is what every existing row gets.

ALTER TABLE games ADD COLUMN wine_prefix_path TEXT NOT NULL DEFAULT '';
