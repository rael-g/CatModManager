CREATE TABLE IF NOT EXISTS mount_working_folders (
    mount_point TEXT NOT NULL,
    folder_path TEXT NOT NULL,
    PRIMARY KEY (mount_point, folder_path)
);
