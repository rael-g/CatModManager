using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using CatModManager.PluginSdk;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Services.Downloads;

public sealed class SqliteDownloadStore : IDownloadStore
{
    private readonly AppDatabase _db;

    public SqliteDownloadStore(AppDatabase db) => _db = db;

    public IReadOnlyList<DownloadRecord> Load()
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, game_id, position, source, reference, name, version, mod_group,
                   file_path, state, message, installer, added_at, choices, wants, hold
            FROM downloads ORDER BY position, id
            """;

        var records = new List<DownloadRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) records.Add(Read(reader));
        return records;
    }

    public void Save(DownloadRecord record)
    {
        using var conn = _db.Open();

        var values = new (string, object)[]
        {
            ("@game", record.GameId), ("@position", record.Position), ("@source", record.Source),
            ("@reference", record.Reference), ("@name", record.Name),
            ("@version", (object?)record.Version ?? DBNull.Value),
            ("@group", (object?)record.Group ?? DBNull.Value),
            ("@path", record.FilePath), ("@state", record.State.ToString()),
            ("@message", (object?)record.Message ?? DBNull.Value),
            ("@installer", (object?)record.Choices?.Installer ?? DBNull.Value),
            ("@choices", (object?)record.Choices?.Data ?? DBNull.Value),
            ("@added", record.AddedAt.ToString("O", CultureInfo.InvariantCulture)),
            ("@wants", record.Wants.Count == 0 ? DBNull.Value : JsonSerializer.Serialize(record.Wants)),
            ("@hold", (int)record.Hold),
            ("@id", record.Id),
        };

        if (record.Id == 0)
        {
            Db.Execute(conn, null, """
                INSERT INTO downloads (game_id, position, source, reference, name, version, mod_group,
                                       file_path, state, message, installer, choices, added_at, wants, hold)
                VALUES (@game, @position, @source, @reference, @name, @version, @group,
                        @path, @state, @message, @installer, @choices, @added, @wants, @hold)
                """, values);
            record.Id = Db.ScalarLong(conn, null, "SELECT last_insert_rowid()");
        }
        else
        {
            Db.Execute(conn, null, """
                UPDATE downloads SET game_id = @game, position = @position, source = @source,
                    reference = @reference, name = @name, version = @version, mod_group = @group,
                    file_path = @path, state = @state, message = @message, installer = @installer,
                    choices = @choices,
                    added_at = @added, wants = @wants, hold = @hold
                WHERE id = @id
                """, values);
        }
    }

    public void Delete(long id)
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, "DELETE FROM downloads WHERE id = @id", ("@id", id));
    }

    private static DownloadRecord Read(SqliteDataReader reader) => new()
    {
        Id        = reader.GetInt64(0),
        GameId    = reader.GetInt64(1),
        Position  = reader.GetInt64(2),
        Source    = reader.GetString(3),
        Reference = reader.GetString(4),
        Name      = reader.GetString(5),
        Version   = reader.IsDBNull(6) ? null : reader.GetString(6),
        Group     = reader.IsDBNull(7) ? null : reader.GetString(7),
        FilePath  = reader.GetString(8),
        State     = Enum.Parse<DownloadState>(reader.GetString(9)),
        Message   = reader.IsDBNull(10) ? null : reader.GetString(10),
        Choices   = reader.IsDBNull(11) || reader.IsDBNull(13)
            ? null
            : new InstallerChoices(reader.GetString(11), reader.GetString(13)),
        AddedAt   = DateTime.Parse(reader.GetString(12), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        Wants     = reader.IsDBNull(14) ? [] : JsonSerializer.Deserialize<List<ImportWant>>(reader.GetString(14)) ?? [],
        Hold      = (ImportHold)reader.GetInt32(15),
    };
}
