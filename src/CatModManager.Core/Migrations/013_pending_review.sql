CREATE TABLE IF NOT EXISTS pending_review (
    mount_point TEXT    NOT NULL,
    rel_path    TEXT    NOT NULL,
    size_bytes  INTEGER NOT NULL,
    PRIMARY KEY (mount_point, rel_path)
);
