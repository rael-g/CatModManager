-- What each plugin keeps per profile, as JSON. It travels with the profile.

CREATE TABLE plugin_profile_data (
    profile_id INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,
    plugin_id  TEXT    NOT NULL,
    key        TEXT    NOT NULL,
    value      TEXT    NOT NULL,
    PRIMARY KEY (profile_id, plugin_id, key)
);
