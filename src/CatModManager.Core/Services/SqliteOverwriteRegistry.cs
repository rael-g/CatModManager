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

    public Task<IReadOnlyList<(string Path, long ProfileId)>> OwnersAsync() => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = "SELECT folder_path, profile_id FROM overwrite_folders WHERE profile_id <> 0";

        var owners = new List<(string, long)>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) owners.Add((reader.GetString(0), reader.GetInt64(1)));

        return (IReadOnlyList<(string Path, long ProfileId)>)owners;
    });

    public Task RegisterAsync(long gameId, string folderPath, string mountPointId, long profileId = 0) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, """
            INSERT INTO overwrite_folders (game_id, folder_path, mount_point_id, profile_id)
            VALUES (@game, @path, @mount, @profile)
            ON CONFLICT(game_id, folder_path) DO UPDATE SET
                mount_point_id = @mount,
                profile_id     = CASE WHEN profile_id = 0 THEN @profile ELSE profile_id END
            """,
            ("@game", gameId), ("@path", ModFolderReconciler.PathKey(folderPath)), ("@mount", mountPointId),
            ("@profile", profileId));
    });

    public Task ForgetAsync(long gameId, string folderPath) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null,
            "DELETE FROM overwrite_folders WHERE game_id = @game AND folder_path = @path",
            ("@game", gameId), ("@path", ModFolderReconciler.PathKey(folderPath)));
    });

    public Task DisownAsync(long profileId, string folderPath) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null,
            "UPDATE overwrite_folders SET profile_id = 0 WHERE profile_id = @profile AND folder_path = @path",
            ("@profile", profileId), ("@path", ModFolderReconciler.PathKey(folderPath)));
    });
}
