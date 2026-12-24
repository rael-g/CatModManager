using System;
using System.Collections.Generic;
using System.Text.Json;
using CatModManager.VirtualFileSystem;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Services;

public class SqliteHardlinkStateStore : IHardlinkStateStore
{
    private readonly AppDatabase _db;

    public SqliteHardlinkStateStore(AppDatabase db) => _db = db;

    public void Save(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries)
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        Insert(conn, tx, mountPoint, entries);
        tx.Commit();
    }

    public void Replace(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries)
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        using (var delete = conn.CreateCommand())
        {
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM hardlink_entries WHERE mount_point = @mp";
            delete.Parameters.AddWithValue("@mp", mountPoint);
            delete.ExecuteNonQuery();
        }

        Insert(conn, tx, mountPoint, entries);
        tx.Commit();
    }

    private static void Insert(
        SqliteConnection conn, SqliteTransaction tx, string mountPoint, IReadOnlyList<HardlinkStateEntry> entries)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO hardlink_entries (mount_point, rel_path, dest_path, backup_path, identity, changed_at)
            VALUES (@mp, @rel, @dest, @back, @id, @at)
            """;
        var mp   = cmd.Parameters.Add("@mp",   SqliteType.Text);
        var rel  = cmd.Parameters.Add("@rel",  SqliteType.Text);
        var dest = cmd.Parameters.Add("@dest", SqliteType.Text);
        var back = cmd.Parameters.Add("@back", SqliteType.Text);
        var id   = cmd.Parameters.Add("@id",   SqliteType.Text);
        var at   = cmd.Parameters.Add("@at",   SqliteType.Text);
        mp.Value = mountPoint;
        cmd.Prepare();

        foreach (var e in entries)
        {
            rel.Value  = e.RelPath;
            dest.Value = e.DestPath;
            back.Value = (object?)e.BackupPath ?? DBNull.Value;
            id.Value   = (object?)e.Identity   ?? DBNull.Value;
            at.Value   = (object?)e.ChangedAt?.ToString("O") ?? DBNull.Value;
            cmd.ExecuteNonQuery();
        }
    }

    public void Restamp(IReadOnlyDictionary<string, DateTime> changedAtByDestPath)
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        foreach (var (destPath, changedAtUtc) in changedAtByDestPath)
            Db.Execute(conn, tx, "UPDATE hardlink_entries SET changed_at = @at WHERE dest_path = @dest",
                ("@at", changedAtUtc.ToString("O")), ("@dest", destPath));

        tx.Commit();
    }

    public IReadOnlyList<HardlinkStateEntry> Load(string? mountPoint)
    {
        var result = new List<HardlinkStateEntry>();
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            if (mountPoint != null)
            {
                cmd.CommandText = "SELECT rel_path, dest_path, backup_path, identity, changed_at FROM hardlink_entries WHERE mount_point = @mp";
                cmd.Parameters.AddWithValue("@mp", mountPoint);
            }
            else
            {
                cmd.CommandText = "SELECT rel_path, dest_path, backup_path, identity, changed_at FROM hardlink_entries";
            }
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(new HardlinkStateEntry(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : ParseUtc(reader.GetString(4))));
        }
        catch { }
        return result;
    }

    private static DateTime? ParseUtc(string s) =>
        DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : null;

    public void Clear(string? mountPoint)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            if (mountPoint != null)
            {
                cmd.CommandText = """
                    DELETE FROM hardlink_entries WHERE mount_point = @mp;
                    DELETE FROM mounts           WHERE mount_point = @mp;
                    """;
                cmd.Parameters.AddWithValue("@mp", mountPoint);
            }
            else
            {
                cmd.CommandText = """
                    DELETE FROM hardlink_entries;
                    DELETE FROM mounts;
                    """;
            }
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    public void BeginMount(string mountPoint, DateTime startedAtUtc)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO mounts (mount_point, started_at) VALUES (@mp, @at)
                ON CONFLICT(mount_point) DO UPDATE SET started_at = @at, existing_files = NULL
                """;
            cmd.Parameters.AddWithValue("@mp", mountPoint);
            cmd.Parameters.AddWithValue("@at", startedAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    public DateTime? MountStart(string mountPoint)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = "SELECT started_at FROM mounts WHERE mount_point = @mp";
            cmd.Parameters.AddWithValue("@mp", mountPoint);

            return cmd.ExecuteScalar() is string s
                && DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
                ? at
                : null;
        }
        catch { return null; }
    }

    public void RecordExistingFiles(string mountPoint, IReadOnlyList<string> names)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = "UPDATE mounts SET existing_files = @names WHERE mount_point = @mp";
            cmd.Parameters.AddWithValue("@mp", mountPoint);
            cmd.Parameters.AddWithValue("@names", JsonSerializer.Serialize(names));
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    public IReadOnlyList<string>? ExistingFiles(string mountPoint)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = "SELECT existing_files FROM mounts WHERE mount_point = @mp";
            cmd.Parameters.AddWithValue("@mp", mountPoint);

            return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<string[]>(json) : null;
        }
        catch { return null; }
    }

    public void RecordOwner(string mountPoint, MountOwner owner)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE mounts SET game_id = @game, profile_name = @profile, profile_id = @id
                WHERE mount_point = @mp
                """;
            cmd.Parameters.AddWithValue("@mp", mountPoint);
            cmd.Parameters.AddWithValue("@game", owner.GameId);
            cmd.Parameters.AddWithValue("@profile", owner.ProfileName);
            cmd.Parameters.AddWithValue("@id", owner.ProfileId);
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    public MountOwner? OwnerOf(string mountPoint)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = "SELECT game_id, profile_name, profile_id FROM mounts WHERE mount_point = @mp";
            cmd.Parameters.AddWithValue("@mp", mountPoint);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            long gameId = reader.GetInt64(0);

            return gameId == 0 ? null : new MountOwner(gameId, reader.GetString(1), reader.GetInt64(2));
        }
        catch { return null; }
    }

    public IReadOnlyList<string> StartedMounts()
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = "SELECT mount_point FROM mounts";

            var points = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) points.Add(reader.GetString(0));

            return points;
        }
        catch { return []; }
    }

    public void SaveUnanswered(string mountPoint, IReadOnlyList<AppearedFile> files)
    {
        try
        {
            using var conn = _db.Open();
            using var tx   = conn.BeginTransaction();

            using (var clear = conn.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM pending_review WHERE mount_point = @mp";
                clear.Parameters.AddWithValue("@mp", mountPoint);
                clear.ExecuteNonQuery();
            }

            foreach (var file in files)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR REPLACE INTO pending_review (mount_point, rel_path, size_bytes)
                    VALUES (@mp, @rel, @size)
                    """;
                cmd.Parameters.AddWithValue("@mp",   mountPoint);
                cmd.Parameters.AddWithValue("@rel",  file.RelPath);
                cmd.Parameters.AddWithValue("@size", file.Size);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
        catch { }
    }

    public IReadOnlyList<AppearedFile> Unanswered(string mountPoint)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = "SELECT rel_path, size_bytes FROM pending_review WHERE mount_point = @mp";
            cmd.Parameters.AddWithValue("@mp", mountPoint);

            var files = new List<AppearedFile>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                files.Add(new AppearedFile(reader.GetString(0), reader.GetInt64(1)));

            return files;
        }
        catch { return []; }
    }

    public void RecordWorkingFolders(string mountPoint, IReadOnlyList<string> folders)
    {
        try
        {
            using var conn = _db.Open();
            using var tx   = conn.BeginTransaction();

            using (var clear = conn.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM mount_working_folders WHERE mount_point = @mp";
                clear.Parameters.AddWithValue("@mp", mountPoint);
                clear.ExecuteNonQuery();
            }

            foreach (var folder in folders)
            {
                if (string.IsNullOrWhiteSpace(folder)) continue;

                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR IGNORE INTO mount_working_folders (mount_point, folder_path)
                    VALUES (@mp, @path)
                    """;
                cmd.Parameters.AddWithValue("@mp", mountPoint);
                cmd.Parameters.AddWithValue("@path", folder);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
        catch { }
    }

    public IReadOnlyList<string> WorkingFolders(string mountPoint)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = "SELECT folder_path FROM mount_working_folders WHERE mount_point = @mp";
            cmd.Parameters.AddWithValue("@mp", mountPoint);

            var folders = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) folders.Add(reader.GetString(0));

            return folders;
        }
        catch { return []; }
    }

    public void RecordCaptureTarget(string mountPoint, string root, string mountPointId)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE mounts SET capture_root = @root, mount_point_id = @id
                WHERE mount_point = @mp
                """;
            cmd.Parameters.AddWithValue("@mp", mountPoint);
            cmd.Parameters.AddWithValue("@root", root);
            cmd.Parameters.AddWithValue("@id", mountPointId);
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    public (string Root, string MountPointId)? CaptureTargetOf(string mountPoint)
    {
        try
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = "SELECT capture_root, mount_point_id FROM mounts WHERE mount_point = @mp";
            cmd.Parameters.AddWithValue("@mp", mountPoint);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            string root = reader.GetString(0);
            return root.Length == 0 ? null : (root, reader.GetString(1));
        }
        catch { return null; }
    }
}
