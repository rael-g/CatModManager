-- What is remembered about the plugins as a whole, such as a window closed for good.
CREATE TABLE plugin_marks (
    name  TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
