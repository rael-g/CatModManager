-- What the user already said about a path that appears in the game folder.
--
-- The files that bother a heavy setup are a dozen stable names that come back every session, so the
-- question is asked once and answered from here from then on. A decision covers the path and
-- everything under it, which is what keeps a cache folder from becoming a thousand rows.
--
-- Keyed by game rather than by profile: d3d11.log belongs to the ENB, and the ENB belongs to the
-- installation as much as the tool that writes the file does.

CREATE TABLE IF NOT EXISTS file_decisions (
    game_id     INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE,
    rel_path    TEXT    NOT NULL,
    disposition TEXT    NOT NULL,
    decided_at  TEXT    NOT NULL,
    PRIMARY KEY (game_id, rel_path)
);
