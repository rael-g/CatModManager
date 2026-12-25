using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Imports;

/// <summary>One package of a mod of an import.</summary>
public sealed record ImportPart(RecipePackageEntry Entry)
{
    /// <summary>The package, once it is on this machine.</summary>
    public string? Path { get; init; }

    /// <summary>That file is not the one of the recipe.</summary>
    public bool Differs { get; init; }

    /// <summary>What to copy from it, once nothing is left to ask.</summary>
    public ImportAnswer? Answer { get; init; }

    /// <summary>What was copied from it into the folder of the mod.</summary>
    public IReadOnlyList<FileMove>? Copied { get; init; }
}

/// <param name="Recorded">It is the result the recipe recorded, so the package has to hold all of it.</param>
public sealed record ImportAnswer(IReadOnlyList<FileMove> Moves, InstallerChoices? Choices, bool Recorded)
{
    /// <summary>What the user is to be told about it, or null.</summary>
    public string? Note { get; init; }
}

/// <summary>A mod of an import, by what it is to become.</summary>
public sealed record ImportMod
{
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public IReadOnlyList<string> Groups { get; init; } = [];
    public bool Pinned { get; init; }

    /// <summary>The game had it, so its groups, which are the game's, are left as they are.</summary>
    public bool OfTheGame { get; init; }
    public string? MountPointId { get; init; }

    /// <summary>In the order they are installed. A mod the game already had has none.</summary>
    public IReadOnlyList<ImportPart> Parts { get; init; } = [];
}

/// <param name="Position">The place of the mod in the list, the top first.</param>
/// <param name="Folder">The folder of the mod, once it has one.</param>
/// <param name="Done">It is in the profile.</param>
public sealed record StoredImportMod(int Position, ImportMod Mod, string? Folder = null, bool Done = false);

public sealed record StoredImport(long Id, long GameId, long ProfileId, IReadOnlyList<StoredImportMod> Mods)
{
    /// <summary>Its profile is not yet whole. One found so by a pass was cut short, and is undone.</summary>
    public bool Preparing { get; init; }

    /// <summary>The capture folders made for its profile while being prepared.</summary>
    public IReadOnlyList<string> Captures { get; init; } = [];

    /// <summary>The ids of the mount points it adds to the game.</summary>
    public IReadOnlyList<string> MountPoints { get; init; } = [];
}

/// <summary>What is left of each import. It goes with its profile.</summary>
public sealed class ImportStore(AppDatabase database)
{
    /// <summary>Creates the profile of an import together with the import, still being prepared.</summary>
    public (long Id, long ProfileId) Prepare(long gameId, string profileName)
    {
        using var conn = database.Open();
        using var tx   = conn.BeginTransaction();

        Db.Execute(conn, tx, "INSERT INTO profiles (game_id, name) VALUES (@g, @n)",
            ("@g", gameId), ("@n", profileName));
        var profile = Db.ScalarLong(conn, tx, "SELECT last_insert_rowid()");

        Db.Execute(conn, tx, "INSERT INTO imports (game_id, profile_id) VALUES (@g, @p)",
            ("@g", gameId), ("@p", profile));
        var id = Db.ScalarLong(conn, tx, "SELECT last_insert_rowid()");

        tx.Commit();
        return (id, profile);
    }

    public void SetCaptures(long importId, IReadOnlyList<string> folders)
    {
        using var conn = database.Open();
        Db.Execute(conn, null, "UPDATE imports SET captures = @c WHERE id = @i",
            ("@i", importId), ("@c", JsonSerializer.Serialize(folders)));
    }

    public void SetMountPoints(long importId, IReadOnlyList<string> ids)
    {
        using var conn = database.Open();
        Db.Execute(conn, null, "UPDATE imports SET mount_points = @m WHERE id = @i",
            ("@i", importId), ("@m", JsonSerializer.Serialize(ids)));
    }

    /// <summary>The mount points of a game that a mod or a capture folder of it is at, but for a profile.</summary>
    public IReadOnlySet<string> UsedMountPoints(long gameId, long exceptProfileId)
    {
        using var conn = database.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT mount_point_id FROM game_mods WHERE game_id = @g
            UNION SELECT e.mount_point_id FROM profile_entries e JOIN profiles p ON p.id = e.profile_id
                  WHERE p.game_id = @g AND p.id <> @p
            UNION SELECT mount_point_id FROM overwrite_folders WHERE game_id = @g AND profile_id <> @p
            """;
        cmd.Parameters.AddWithValue("@g", gameId);
        cmd.Parameters.AddWithValue("@p", exceptProfileId);

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            if (!reader.IsDBNull(0)) ids.Add(reader.GetString(0));
        return ids;
    }

    /// <summary>Ends the preparation, with what there is to do.</summary>
    public void Ready(long importId, IReadOnlyList<StoredImportMod> mods)
    {
        using var conn = database.Open();
        using var tx   = conn.BeginTransaction();

        foreach (var mod in mods)
            Db.Execute(conn, tx, """
                INSERT INTO import_mods (import_id, position, mod, folder, done)
                VALUES (@i, @pos, @mod, @folder, @done)
                """,
                ("@i", importId), ("@pos", mod.Position), ("@mod", JsonSerializer.Serialize(mod.Mod)),
                ("@folder", (object?)mod.Folder ?? DBNull.Value), ("@done", mod.Done ? 1 : 0));

        Db.Execute(conn, tx, "UPDATE imports SET preparing = 0 WHERE id = @i", ("@i", importId));
        tx.Commit();
    }

    public IReadOnlyList<StoredImport> LoadAll()
    {
        using var conn = database.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT i.id, i.game_id, i.profile_id, i.preparing, i.captures, m.position, m.mod, m.folder, m.done, i.mount_points
            FROM imports i LEFT JOIN import_mods m ON m.import_id = i.id
            ORDER BY i.id, m.position
            """;

        var imports = new List<StoredImport>();
        var mods = new List<StoredImportMod>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var id = reader.GetInt64(0);
            if (imports.Count == 0 || imports[^1].Id != id)
            {
                mods = [];
                imports.Add(new StoredImport(id, reader.GetInt64(1), reader.GetInt64(2), mods)
                {
                    Preparing = reader.GetInt32(3) != 0,
                    Captures = reader.IsDBNull(4) ? [] : JsonSerializer.Deserialize<List<string>>(reader.GetString(4))!,
                    MountPoints = reader.IsDBNull(9) ? [] : JsonSerializer.Deserialize<List<string>>(reader.GetString(9))!,
                });
            }

            if (!reader.IsDBNull(5))
                mods.Add(new StoredImportMod(
                    reader.GetInt32(5), JsonSerializer.Deserialize<ImportMod>(reader.GetString(6))!,
                    reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetInt32(8) != 0));
        }

        return imports;
    }

    public void Save(long importId, StoredImportMod mod)
    {
        using var conn = database.Open();
        Db.Execute(conn, null, """
            UPDATE import_mods SET mod = @mod, folder = @folder, done = @done
            WHERE import_id = @i AND position = @pos
            """,
            ("@i", importId), ("@pos", mod.Position), ("@mod", JsonSerializer.Serialize(mod.Mod)),
            ("@folder", (object?)mod.Folder ?? DBNull.Value), ("@done", mod.Done ? 1 : 0));
    }

    public void Remove(long importId, int position)
    {
        using var conn = database.Open();
        Db.Execute(conn, null, "DELETE FROM import_mods WHERE import_id = @i AND position = @pos",
            ("@i", importId), ("@pos", position));
    }

    public void Delete(long importId)
    {
        using var conn = database.Open();
        Db.Execute(conn, null, "DELETE FROM imports WHERE id = @i", ("@i", importId));
    }
}
