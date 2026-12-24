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

public sealed record StoredImport(long Id, long GameId, long ProfileId, IReadOnlyList<StoredImportMod> Mods);

/// <summary>What is left of each import. It goes with its profile.</summary>
public sealed class ImportStore(AppDatabase database)
{
    public long Create(long gameId, long profileId, IReadOnlyList<StoredImportMod> mods)
    {
        using var conn = database.Open();
        using var tx   = conn.BeginTransaction();

        Db.Execute(conn, tx, "INSERT INTO imports (game_id, profile_id) VALUES (@g, @p)",
            ("@g", gameId), ("@p", profileId));
        var id = Db.ScalarLong(conn, tx, "SELECT last_insert_rowid()");

        foreach (var mod in mods)
            Db.Execute(conn, tx, """
                INSERT INTO import_mods (import_id, position, mod, folder, done)
                VALUES (@i, @pos, @mod, @folder, @done)
                """,
                ("@i", id), ("@pos", mod.Position), ("@mod", JsonSerializer.Serialize(mod.Mod)),
                ("@folder", (object?)mod.Folder ?? DBNull.Value), ("@done", mod.Done ? 1 : 0));

        tx.Commit();
        return id;
    }

    public IReadOnlyList<StoredImport> LoadAll()
    {
        using var conn = database.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT i.id, i.game_id, i.profile_id, m.position, m.mod, m.folder, m.done
            FROM imports i JOIN import_mods m ON m.import_id = i.id
            ORDER BY i.id, m.position
            """;

        var rows = new List<(long Id, long Game, long Profile, StoredImportMod Mod)>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            rows.Add((reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), new StoredImportMod(
                reader.GetInt32(3), JsonSerializer.Deserialize<ImportMod>(reader.GetString(4))!,
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetInt32(6) != 0)));

        return rows.GroupBy(r => (r.Id, r.Game, r.Profile))
            .Select(g => new StoredImport(g.Key.Id, g.Key.Game, g.Key.Profile, g.Select(r => r.Mod).ToList()))
            .ToList();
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
