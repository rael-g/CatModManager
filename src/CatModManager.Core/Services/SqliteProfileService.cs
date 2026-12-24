using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Services;

/// <summary>
/// Profiles in cmm.db, replacing the per-profile TOML file.
///
/// Saving is delete-then-insert inside one transaction rather than a diff. The lists are short —
/// hundreds of mods at the very most — and a diff would have to reason about rows moving position,
/// which is exactly the kind of bookkeeping that loses a mod. One transaction means a failed save
/// leaves the previous profile intact, which the temp-file-and-swap dance in the TOML service was
/// approximating.
/// </summary>
public class SqliteProfileService : IProfileService
{
    private readonly AppDatabase _db;

    private readonly IPluginDataStore? _pluginData;

    public SqliteProfileService(AppDatabase db, IPluginDataStore? pluginData = null)
    {
        _db = db;
        _pluginData = pluginData;
    }

    public Task<long> SaveProfileAsync(Profile profile)
    {
        if (profile.Id == 0 && profile.CopiedFrom != 0) _pluginData?.Gather(profile.CopiedFrom);

        return Task.Run(() => Save(profile));
    }

    public Task<Profile?> LoadProfileAsync(long profileId) => Task.Run(() => Load(profileId));

    public Task<IReadOnlyList<ProfileSummary>> ListProfilesAsync(long? gameId) => Task.Run(() =>
        List(gameId == null ? "WHERE game_id IS NULL" : "WHERE game_id = @g",
             gameId == null ? Array.Empty<(string, object)>() : new[] { ("@g", (object)gameId.Value) }));

    public Task<IReadOnlyList<ProfileSummary>> ListAllProfilesAsync() => Task.Run(() =>
        List("", Array.Empty<(string, object)>()));

    public Task DeleteProfileAsync(long profileId) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        Db.Execute(conn, tx, "DELETE FROM profile_entries WHERE profile_id = @p", ("@p", profileId));
        Db.Execute(conn, tx, "DELETE FROM profiles WHERE id = @p", ("@p", profileId));

        tx.Commit();
    });

    /// <summary>
    /// One statement, because the child rows point at the id and not at the name. Nothing has to be
    /// updated alongside it, so there is no half-renamed state to survive.
    /// </summary>
    public Task RenameProfileAsync(long profileId, string newName) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, "UPDATE profiles SET name = @n WHERE id = @p",
                   ("@n", newName), ("@p", profileId));
    });

    /// <inheritdoc/>
    public Task AddCaptureFolderAsync(long profileId, string folderPath, string mountPointId,
                                      bool enabled = true) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        if (Db.ScalarLongOrNull(conn, tx, "SELECT game_id FROM profiles WHERE id = @p",
                                ("@p", profileId)) is not long gameId) return;

        var path = ModFolderReconciler.PathKey(folderPath);

        Db.Execute(conn, tx, """
            INSERT OR IGNORE INTO game_mods (game_id, mod_root_path, name, category, version)
            VALUES (@g, @path, @name, @cat, @ver)
            """,
            ("@g", gameId), ("@path", path), ("@name", Path.GetFileName(path)),
            ("@cat", Mod.NoGroup), ("@ver", new Mod().Version));

        Db.Execute(conn, tx, """
            INSERT INTO profile_entries (profile_id, position, game_mod_id,
                                         is_enabled, priority, mount_point_id, is_pinned)
            SELECT @p,
                   (SELECT COALESCE(MIN(position), 1) - 1 FROM profile_entries WHERE profile_id = @p),
                   m.id, @enabled,
                   (SELECT COALESCE(MAX(priority), -1) + 1 FROM profile_entries WHERE profile_id = @p),
                   @mount, 1
            FROM game_mods m
            WHERE m.game_id = @g AND m.mod_root_path = @path
              AND m.id NOT IN (SELECT game_mod_id FROM profile_entries
                               WHERE profile_id = @p AND game_mod_id IS NOT NULL)
            """,
            ("@p", profileId), ("@g", gameId), ("@path", path), ("@mount", mountPointId),
            ("@enabled", enabled ? 1 : 0));

        tx.Commit();
    });

    /// <inheritdoc/>
    public Task UninstallModAsync(long gameId, string modRootPath) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        Db.Execute(conn, tx, """
            DELETE FROM profile_entries
             WHERE game_mod_id IN (SELECT id FROM game_mods
                                    WHERE game_id = @g AND mod_root_path = @path)
            """, ("@g", gameId), ("@path", modRootPath));

        Db.Execute(conn, tx, "DELETE FROM game_mods WHERE game_id = @g AND mod_root_path = @path",
                   ("@g", gameId), ("@path", modRootPath));

        tx.Commit();
    });


    private long Save(Profile profile)
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        if (profile.Id == 0)
        {
            Db.Execute(conn, tx, "INSERT INTO profiles (game_id, name) VALUES (@g, @name)",
                ("@g", (object?)profile.GameId ?? DBNull.Value), ("@name", profile.Name));

            profile.Id = Db.ScalarLong(conn, tx, "SELECT last_insert_rowid()");

            Db.Execute(conn, tx, """
                INSERT INTO plugin_profile_data (profile_id, plugin_id, key, value)
                SELECT @id, plugin_id, key, value FROM plugin_profile_data WHERE profile_id = @from
                """, ("@id", profile.Id), ("@from", profile.CopiedFrom));
        }
        else if (Db.Execute(conn, tx, "UPDATE profiles SET game_id = @g, name = @name WHERE id = @id",
                     ("@id", profile.Id), ("@g", (object?)profile.GameId ?? DBNull.Value),
                     ("@name", profile.Name)) == 0)
        {
            return profile.Id;
        }

        Db.Execute(conn, tx, "DELETE FROM profile_entries WHERE profile_id = @p", ("@p", profile.Id));

        SaveInventory(conn, tx, profile);
        SaveEntries(conn, tx, profile);

        tx.Commit();
        return profile.Id;
    }

    /// <summary>
    /// Writes what this profile says is installed into the game's inventory.
    ///
    /// The inventory belongs to the game, but the profile is what knows about a mod the moment it is
    /// installed — so this is where a new mod first reaches the database. A parked profile has no
    /// game to hang one on, and nothing is written for it.
    /// </summary>
    private static void SaveInventory(SqliteConnection conn, SqliteTransaction tx, Profile profile)
    {
        if (profile.GameId is not { } gameId) return;

        var installed = (profile.Mods ?? new List<Mod>())
            .Where(m => !string.IsNullOrEmpty(m.ModRootPath))
            .GroupBy(m => m.ModRootPath).Select(g => g.Last())
            .ToList();

        foreach (var m in installed)
        {
            Db.Execute(conn, tx, """
                INSERT INTO game_mods (game_id, mod_root_path, name, category, version, mount_point_id)
                VALUES (@g, @path, @name, @cat, @ver, @mount)
                ON CONFLICT(game_id, mod_root_path) DO UPDATE SET
                    name = excluded.name, category = excluded.category,
                    version = excluded.version,
                    mount_point_id = COALESCE(excluded.mount_point_id, mount_point_id)
                """,
                ("@g", gameId), ("@path", m.ModRootPath!), ("@name", m.Name ?? ""),
                ("@cat", m.Group ?? Mod.NoGroup), ("@ver", m.Version ?? "1.0.0"),
                ("@mount", (object?)m.GameMountPointId ?? DBNull.Value));

            SaveGroups(conn, tx, gameId, m);
        }

        PruneInventory(conn, tx, gameId, profile.Id,
                       installed.Select(m => m.ModRootPath!).ToList());
    }

    /// <summary>
    /// Rewrites the mod's extra groups. The main group is the inventory row's own column, so it is
    /// not written here — what is stored is the membership that column cannot hold.
    /// </summary>
    private static void SaveGroups(SqliteConnection conn, SqliteTransaction tx, long gameId, Mod mod)
    {
        if (Db.ScalarLongOrNull(conn, tx,
                "SELECT id FROM game_mods WHERE game_id = @g AND mod_root_path = @path",
                ("@g", gameId), ("@path", mod.ModRootPath!)) is not long gameModId) return;

        Db.Execute(conn, tx, "DELETE FROM game_mod_groups WHERE game_mod_id = @m", ("@m", gameModId));

        foreach (var group in mod.Groups)
        {
            if (string.Equals(group, mod.Group, StringComparison.OrdinalIgnoreCase)) continue;
            Db.Execute(conn, tx,
                "INSERT OR IGNORE INTO game_mod_groups (game_mod_id, name) VALUES (@m, @name)",
                ("@m", gameModId), ("@name", group));
        }
    }

    /// <summary>
    /// Drops inventory rows this profile no longer lists — but only the ones no other profile of the
    /// same game still refers to.
    ///
    /// The narrower rule is not caution, it is a bug that was caught on real data. Importing the
    /// developer's own profiles, NewProfile and Starfield shared a game, and NewProfile's three mods
    /// were not among Starfield's thirty-eight. Saving Starfield second deleted them from the
    /// inventory, and the cascade took NewProfile's entries with them: three enabled mods became
    /// zero, silently.
    ///
    /// What survives is a mod some other profile asked for whose files are gone. That shows up
    /// broken, which is what it is — and is what happened before the split too, when each profile
    /// kept its own list. Vanishing from a profile the user was not looking at is the worse of the
    /// two.
    /// </summary>
    private static void PruneInventory(SqliteConnection conn, SqliteTransaction tx, long gameId,
                                       long profileId, IReadOnlyList<string> keepPaths)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("@g", gameId);
        cmd.Parameters.AddWithValue("@self", profileId);

        var placeholders = new List<string>();
        for (int i = 0; i < keepPaths.Count; i++)
        {
            placeholders.Add($"@p{i}");
            cmd.Parameters.AddWithValue($"@p{i}", keepPaths[i]);
        }

        var notListed = keepPaths.Count == 0
            ? ""
            : $" AND mod_root_path NOT IN ({string.Join(", ", placeholders)})";

        cmd.CommandText = $"""
            DELETE FROM game_mods
            WHERE game_id = @g{notListed}
              AND id NOT IN (SELECT game_mod_id FROM profile_entries
                             WHERE game_mod_id IS NOT NULL AND profile_id <> @self)
            """;
        cmd.ExecuteNonQuery();
    }

    private static void SaveEntries(SqliteConnection conn, SqliteTransaction tx, Profile profile)
    {
        var mods = profile.Mods ?? new List<Mod>();
        for (int i = 0; i < mods.Count; i++)
        {
            var m = mods[i];

            if (profile.GameId == null || string.IsNullOrEmpty(m.ModRootPath)) continue;

            var gameModId = Db.ScalarLong(conn, tx,
                "SELECT id FROM game_mods WHERE game_id = @g AND mod_root_path = @path",
                ("@g", profile.GameId.Value), ("@path", m.ModRootPath));

            Db.Execute(conn, tx, """
                INSERT INTO profile_entries (profile_id, position, game_mod_id,
                                             is_enabled, priority, mount_point_id, is_pinned)
                VALUES (@p, @pos, @gm, @enabled, @prio, @mount, @pinned)
                """,
                ("@p", profile.Id), ("@pos", i), ("@gm", gameModId),
                ("@enabled", m.IsEnabled ? 1 : 0), ("@prio", m.Priority),
                ("@mount", (object?)m.MountPointId ?? DBNull.Value),
                ("@pinned", m.IsPinned ? 1 : 0));
        }
    }


    private Profile? Load(long profileId)
    {
        using var conn = _db.Open();

        Profile profile;

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT game_id, name FROM profiles WHERE id = @p";
            cmd.Parameters.AddWithValue("@p", profileId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            profile = new Profile
            {
                Id     = profileId,
                GameId = reader.IsDBNull(0) ? null : reader.GetInt64(0),
                Name   = reader.GetString(1),
            };
        }

        LoadMods(conn, profile);

        return profile;
    }

    /// <summary>
    /// The list the user sees: this profile's own entries, in order, followed by anything installed
    /// for the game that this profile has never had an opinion about.
    ///
    /// That tail is the point of the split: a mod installed while another profile was open belongs
    /// to the game, so it appears here — unticked, because enabling a mod in a profile the user was
    /// not looking at changes how their game runs without them asking.
    /// </summary>
    private static void LoadMods(SqliteConnection conn, Profile profile)
    {
        var seen   = new HashSet<long>();
        var extras = ExtraGroups(conn, profile.GameId);

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT e.game_mod_id, e.is_enabled, e.priority, e.mount_point_id,
                       m.name, m.mod_root_path,
                       COALESCE(m.category, 'Uncategorized'), COALESCE(m.version, '1.0.0'),
                       e.is_pinned, m.mount_point_id
                FROM profile_entries e
                JOIN game_mods m ON m.id = e.game_mod_id
                WHERE e.profile_id = @p
                ORDER BY e.position
                """;
            cmd.Parameters.AddWithValue("@p", profile.Id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                seen.Add(reader.GetInt64(0));

                var mod = new Mod
                {
                    Name         = reader.GetString(4),
                    ModRootPath  = reader.GetString(5),
                    IsEnabled    = reader.GetInt32(1) != 0,
                    Priority     = reader.GetInt32(2),
                    GameMountPointId = reader.IsDBNull(9) ? null : reader.GetString(9),
                    Version      = reader.GetString(7),
                    IsPinned     = reader.GetInt32(8) != 0,
                };
                mod.MountPointId = !reader.IsDBNull(3) ? reader.GetString(3)
                                 : mod.IsEnabled ? null
                                 : mod.GameMountPointId;
                mod.SetGroups(reader.GetString(6), extras.GetValueOrDefault(reader.GetInt64(0), []));
                profile.Mods.Add(mod);
            }
        }

        if (profile.GameId is not { } gameId) return;

        using (var cmd = conn.CreateCommand())
        {
            // A capture folder is not part of the shared library. The rest of the inventory is: a mod
            // installed under one profile is offered to every other one, switched off. Offering a
            // capture folder that way hands one profile the files another profile kept — and they
            // deploy above every mod, so accepting is the game running on someone else's answers.
            cmd.CommandText = """
                SELECT id, name, mod_root_path, category, version, mount_point_id
                FROM game_mods
                WHERE game_id = @g
                  AND mod_root_path NOT IN (SELECT folder_path FROM overwrite_folders
                                             WHERE game_id = @g)
                ORDER BY id
                """;
            cmd.Parameters.AddWithValue("@g", gameId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (seen.Contains(reader.GetInt64(0))) continue;

                var mod = new Mod
                {
                    Name        = reader.GetString(1),
                    ModRootPath = reader.GetString(2),
                    Version     = reader.GetString(4),
                    IsEnabled   = false,
                    Priority    = profile.Mods.Count,
                    GameMountPointId = reader.IsDBNull(5) ? null : reader.GetString(5),
                };
                mod.MountPointId = mod.GameMountPointId;
                mod.SetGroups(reader.GetString(3), extras.GetValueOrDefault(reader.GetInt64(0), []));
                profile.Mods.Add(mod);
            }
        }
    }

    /// <summary>
    /// The extra groups of every mod in the game's inventory, by inventory id. Empty for a parked
    /// profile, which has no inventory to read.
    /// </summary>
    private static Dictionary<long, List<string>> ExtraGroups(SqliteConnection conn, long? gameId)
    {
        var byMod = new Dictionary<long, List<string>>();
        if (gameId is not { } id) return byMod;

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT g.game_mod_id, g.name
            FROM game_mod_groups g
            JOIN game_mods m ON m.id = g.game_mod_id
            WHERE m.game_id = @g
            ORDER BY g.name
            """;
        cmd.Parameters.AddWithValue("@g", id);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (!byMod.TryGetValue(reader.GetInt64(0), out var groups))
                byMod[reader.GetInt64(0)] = groups = new List<string>();
            groups.Add(reader.GetString(1));
        }
        return byMod;
    }

    private IReadOnlyList<ProfileSummary> List(string where, (string Name, object Value)[] parameters)
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = $"SELECT id, name FROM profiles {where} ORDER BY name";
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);

        var profiles = new List<ProfileSummary>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) profiles.Add(new ProfileSummary(reader.GetInt64(0), reader.GetString(1)));
        return profiles;
    }
}
