-- The bookkeeping of a deployment that worked by moving folders aside.
--
-- Both tables were written by a version that deployed by renaming the game's folder and putting
-- another in its place. Mods are deployed as hard links now, and the code that could undo a swap is
-- gone — which leaves these as rows nothing can read and nothing can act on.
--
-- Dropping rather than leaving them empty: a table in the schema is a claim that something uses it,
-- and the next person to read this file should not have to work out that nothing does.

DROP TABLE IF EXISTS active_mounts;
DROP TABLE IF EXISTS root_swap_entries;
