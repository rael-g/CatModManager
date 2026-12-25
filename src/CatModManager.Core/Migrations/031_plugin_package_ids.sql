-- A plugin's id becomes the id of its package, compared without case. A value under an old id stays
-- where it is when the new id already has one for the same profile and key.

CREATE TABLE plugin_profile_data_by_package (
    profile_id INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,
    plugin_id  TEXT    NOT NULL COLLATE NOCASE,
    key        TEXT    NOT NULL,
    value      TEXT    NOT NULL,
    PRIMARY KEY (profile_id, plugin_id, key)
);

INSERT INTO plugin_profile_data_by_package SELECT profile_id, plugin_id, key, value FROM plugin_profile_data;

DROP TABLE plugin_profile_data;

ALTER TABLE plugin_profile_data_by_package RENAME TO plugin_profile_data;

UPDATE OR IGNORE plugin_profile_data SET plugin_id = CASE plugin_id
    WHEN 'nexus-mods'        THEN 'CmmPlugin.NexusMods'
    WHEN 'nexus-collections' THEN 'CmmPlugin.NexusCollections'
    WHEN 'fomod-installer'   THEN 'CmmPlugin.FomodInstaller'
    WHEN 'bethesda-tools'    THEN 'CmmPlugin.BethesdaTools'
    WHEN 'capcom-re-engine'  THEN 'CmmPlugin.REEngine'
    WHEN 'save-manager'      THEN 'CmmPlugin.SaveManager'
    ELSE plugin_id
END
WHERE plugin_id IN ('nexus-mods', 'nexus-collections', 'fomod-installer', 'bethesda-tools',
                    'capcom-re-engine', 'save-manager');
