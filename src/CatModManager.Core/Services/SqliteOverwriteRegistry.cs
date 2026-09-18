using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.Core.Services;

/// <summary>Capture folders in cmm.db. See <see cref="IOverwriteRegistry"/> for what they are.</summary>
public class SqliteOverwriteRegistry : IOverwriteRegistry
{
    private readonly AppDatabase _db;

    public SqliteOverwriteRegistry(AppDatabase db) => _db = db;

    public Task<IReadOnlyDictionary<string, string>> LoadAsync(long gameId) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = "SELECT folder_path, mount_point_id FROM overwrite_folders WHERE game_id = @game";
        cmd.Parameters.AddWithValue("@game", gameId);

        var folders = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) folders[reader.GetString(0)] = reader.GetString(1);

        return (IReadOnlyDictionary<string, string>)folders;
    });

    public Task<IReadOnlyCollection<string>> OwnedByAsync(long gameId, long profileId) =>
        PathsWhere("profile_id = @profile", gameId, profileId);

    public Task<IReadOnlyCollection<string>> UnownedAsync(long gameId) =>
        PathsWhere("profile_id IS NULL", gameId, 0);

    private Task<IReadOnlyCollection<string>> PathsWhere(string owner, long gameId, long profileId) =>
        Task.Run(() =>
        {
            using var conn = _db.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = $"SELECT folder_path FROM overwrite_folders WHERE game_id = @game AND {owner}";
            cmd.Parameters.AddWithValue("@game", gameId);
            cmd.Parameters.AddWithValue("@profile", profileId);

            var folders = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) folders.Add(reader.GetString(0));

            return (IReadOnlyCollection<string>)folders;
        });

    public Task RegisterAsync(long gameId, long profileId, string folderPath, string mountPointId) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, """
            INSERT INTO overwrite_folders (game_id, folder_path, mount_point_id, profile_id)
            VALUES (@game, @path, @mount, @profile)
            ON CONFLICT(game_id, folder_path) DO UPDATE SET mount_point_id = @mount,
                                                            profile_id     = @profile
            """,
            ("@game", gameId), ("@path", ModFolderReconciler.PathKey(folderPath)),
            ("@mount", mountPointId), ("@profile", profileId));
    });
}
