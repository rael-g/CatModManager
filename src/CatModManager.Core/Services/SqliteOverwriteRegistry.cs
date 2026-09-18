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

    public Task RegisterAsync(long gameId, string folderPath, string mountPointId) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, """
            INSERT INTO overwrite_folders (game_id, folder_path, mount_point_id)
            VALUES (@game, @path, @mount)
            ON CONFLICT(game_id, folder_path) DO UPDATE SET mount_point_id = @mount
            """,
            ("@game", gameId), ("@path", ModFolderReconciler.PathKey(folderPath)), ("@mount", mountPointId));
    });

    public Task ForgetAsync(long gameId, string folderPath) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null,
            "DELETE FROM overwrite_folders WHERE game_id = @game AND folder_path = @path",
            ("@game", gameId), ("@path", ModFolderReconciler.PathKey(folderPath)));
    });
}
