using System;
using System.Collections.Generic;
using System.Text.Json;
using CatModManager.Core.Services;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Plugins;

/// <summary>What the database keeps about plugins.</summary>
internal sealed class PluginRecords(AppDatabase database)
{
    public IReadOnlyList<PluginRecord> All()
    {
        using var conn = database.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, version, proven, owners, off, removal, put_back, died, failed_version, failed_reason
            FROM installed_plugins ORDER BY id
            """;
        using var reader = cmd.ExecuteReader();

        var all = new List<PluginRecord>();
        while (reader.Read())
        {
            string? Text(int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

            all.Add(new PluginRecord(reader.GetString(0), reader.GetString(1))
            {
                Proven = Text(2),
                Owners = Text(3) is { } owners ? JsonSerializer.Deserialize<string[]>(owners) : null,
                Off = reader.GetBoolean(4),
                Removal = (PluginRemoval)reader.GetInt32(5),
                PutBack = reader.GetBoolean(6),
                Died = Text(7),
                FailedVersion = Text(8),
                FailedReason = Text(9),
            });
        }
        return all;
    }

    public PluginRecord? Find(string id)
    {
        foreach (var record in All())
            if (string.Equals(record.Id, id, StringComparison.OrdinalIgnoreCase)) return record;
        return null;
    }

    public void Save(PluginRecord record) => InTransaction((conn, tx) => Save(conn, tx, record));

    /// <summary>Saves the record and forgets that it was being installed, both or neither.</summary>
    public void SaveInstalled(PluginRecord record) => InTransaction((conn, tx) =>
    {
        Save(conn, tx, record);
        Db.Execute(conn, tx, "DELETE FROM plugin_installing WHERE id = @id", ("@id", record.Id));
    });

    /// <summary>Saves the record, if any, and takes away the mark of its loading, both or neither.</summary>
    public void SaveLoaded(string id, PluginRecord? record) => InTransaction((conn, tx) =>
    {
        if (record != null) Save(conn, tx, record);
        Db.Execute(conn, tx, "DELETE FROM plugin_loading WHERE id = @id", ("@id", id));
    });

    private static void Save(SqliteConnection conn, SqliteTransaction tx, PluginRecord record) => Db.Execute(conn, tx, """
        INSERT OR REPLACE INTO installed_plugins
            (id, version, proven, owners, off, removal, put_back, died, failed_version, failed_reason)
        VALUES (@id, @version, @proven, @owners, @off, @removal, @put, @died, @failed, @reason)
        """,
        ("@id", record.Id), ("@version", record.Version), ("@proven", (object?)record.Proven ?? DBNull.Value),
        ("@owners", record.Owners == null ? DBNull.Value : JsonSerializer.Serialize(record.Owners)),
        ("@off", record.Off), ("@removal", (int)record.Removal), ("@put", record.PutBack),
        ("@died", (object?)record.Died ?? DBNull.Value),
        ("@failed", (object?)record.FailedVersion ?? DBNull.Value),
        ("@reason", (object?)record.FailedReason ?? DBNull.Value));

    public void Delete(string id) => InTransaction((conn, tx) =>
    {
        Db.Execute(conn, tx, "DELETE FROM installed_plugins WHERE id = @id", ("@id", id));
        Db.Execute(conn, tx, "DELETE FROM plugin_loading WHERE id = @id", ("@id", id));
    });

    public void MarkInstalling(string id, string version) => Execute(
        "INSERT OR REPLACE INTO plugin_installing (id, version) VALUES (@id, @version)",
        ("@id", id), ("@version", version));

    public IReadOnlyDictionary<string, string> Installing() => Pairs("SELECT id, version FROM plugin_installing");

    public void ForgetInstalling(string id) => Execute("DELETE FROM plugin_installing WHERE id = @id", ("@id", id));

    public void MarkLoading(string id, string version) => Execute(
        "INSERT OR REPLACE INTO plugin_loading (id, version) VALUES (@id, @version)",
        ("@id", id), ("@version", version));

    public IReadOnlyDictionary<string, string> Loading() => Pairs("SELECT id, version FROM plugin_loading");

    public bool SomethingMounted() => Pairs("SELECT mount_point, '' FROM mounts").Count > 0;

    /// <summary>The plugins loaded when what stands was mounted, or null when that was not recorded.</summary>
    public IReadOnlyDictionary<string, string>? MountedPlugins()
    {
        var rows = Pairs("SELECT one, plugins FROM mounted_plugins");
        foreach (var json in rows.Values)
            return new Dictionary<string, string>(
                JsonSerializer.Deserialize<Dictionary<string, string>>(json)!, StringComparer.OrdinalIgnoreCase);
        return null;
    }

    public void RecordMountedPlugins(IReadOnlyDictionary<string, string> plugins) => Execute(
        "INSERT OR REPLACE INTO mounted_plugins (one, plugins) VALUES (1, @plugins)",
        ("@plugins", JsonSerializer.Serialize(plugins)));

    public void CopyProfileData(string id) => InTransaction((conn, tx) =>
    {
        Db.Execute(conn, tx, "DELETE FROM plugin_data_copies WHERE plugin_id = @id", ("@id", id));
        Db.Execute(conn, tx, """
            INSERT INTO plugin_data_copies (plugin_id, profile_id, key, value)
            SELECT plugin_id, profile_id, key, value FROM plugin_profile_data WHERE plugin_id = @id
            """, ("@id", id));
    });

    /// <summary>Puts the copy in the place of the data, for the profiles that are still there.</summary>
    public void PutProfileDataBack(string id) => InTransaction((conn, tx) =>
    {
        Db.Execute(conn, tx, "DELETE FROM plugin_profile_data WHERE plugin_id = @id", ("@id", id));
        Db.Execute(conn, tx, """
            INSERT INTO plugin_profile_data (profile_id, plugin_id, key, value)
            SELECT profile_id, plugin_id, key, value FROM plugin_data_copies
            WHERE plugin_id = @id AND profile_id IN (SELECT id FROM profiles)
            """, ("@id", id));
    });

    public string? Marked(string name)
    {
        using var conn = database.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM plugin_marks WHERE name = @name";
        cmd.Parameters.AddWithValue("@name", name);
        return cmd.ExecuteScalar() as string;
    }

    public void Mark(string name, string value) => Execute(
        "INSERT OR REPLACE INTO plugin_marks (name, value) VALUES (@name, @value)",
        ("@name", name), ("@value", value));

    public IEnumerable<string> CopiedIds() => Pairs("SELECT plugin_id, '' FROM plugin_data_copies").Keys;

    public void DropProfileDataCopy(string id) =>
        Execute("DELETE FROM plugin_data_copies WHERE plugin_id = @id", ("@id", id));

    public void DropProfileData(string id) =>
        Execute("DELETE FROM plugin_profile_data WHERE plugin_id = @id", ("@id", id));

    private IReadOnlyDictionary<string, string> Pairs(string query)
    {
        using var conn = database.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = query;
        using var reader = cmd.ExecuteReader();

        var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read()) pairs[reader.GetValue(0).ToString()!] = reader.GetString(1);
        return pairs;
    }

    private void Execute(string sql, params (string, object)[] parameters) =>
        InTransaction((conn, tx) => Db.Execute(conn, tx, sql, parameters));

    private void InTransaction(Action<SqliteConnection, SqliteTransaction> work)
    {
        using var conn = database.Open();
        using var tx = conn.BeginTransaction();
        work(conn, tx);
        tx.Commit();
    }
}
