using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Services;

public sealed class SqliteInstallDataStore : IInstallDataStore
{
    private readonly AppDatabase _db;

    public SqliteInstallDataStore(AppDatabase db) => _db = db;

    public Task SaveAsync(long gameId, Mod mod, InstallData data) => WriteAsync(gameId, mod, data, replace: true);

    public Task AppendAsync(long gameId, Mod mod, InstallData data) => WriteAsync(gameId, mod, data, replace: false);

    private Task WriteAsync(long gameId, Mod mod, InstallData data, bool replace) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        Db.Execute(conn, tx, """
            INSERT OR IGNORE INTO game_mods (game_id, mod_root_path, name, category, version)
            VALUES (@g, @path, @name, @cat, @ver)
            """,
            ("@g", gameId), ("@path", mod.ModRootPath), ("@name", mod.Name),
            ("@cat", mod.Group), ("@ver", mod.Version));

        if (replace)
            Db.Execute(conn, tx, """
                DELETE FROM mod_install_data WHERE game_mod_id IN
                    (SELECT id FROM game_mods WHERE game_id = @g AND mod_root_path = @path)
                """, ("@g", gameId), ("@path", mod.ModRootPath));

        Db.Execute(conn, tx, """
            INSERT INTO mod_install_data (game_mod_id, position, package_name, package_size, package_sha256,
                package_md5, source, reference, result, files, installed_at, installer, choices)
            SELECT id, (SELECT COALESCE(MAX(position) + 1, 0) FROM mod_install_data WHERE game_mod_id = m.id),
                   @file, @size, @sha, @md5, @source, @reference, @result, @files, @at, @installer, @choices
            FROM game_mods m WHERE game_id = @g AND mod_root_path = @path
            """,
            ("@g", gameId), ("@path", mod.ModRootPath),
            ("@file", OrNull(data.Package?.FileName)), ("@size", OrNull(data.Package?.Size)),
            ("@sha", OrNull(data.Package?.Sha256)), ("@md5", OrNull(data.Package?.Md5)),
            ("@source", OrNull(data.Origin?.Source)), ("@reference", OrNull(data.Origin?.Reference)),
            ("@result", data.Result == null ? DBNull.Value : JsonSerializer.Serialize(data.Result)),
            ("@files", data.Files == null ? DBNull.Value : JsonSerializer.Serialize(data.Files)),
            ("@at", OrNull(data.InstalledAt?.ToUnixTimeMilliseconds())),
            ("@installer", OrNull(data.Choices?.Installer)), ("@choices", OrNull(data.Choices?.Data)));

        tx.Commit();
    });

    private const string Rows = """
        SELECT r.package_name, r.package_size, r.package_sha256, r.package_md5,
               r.source, r.reference, r.result, r.installer, r.choices, r.files, r.installed_at, m.mod_root_path
        FROM mod_install_data r JOIN game_mods m ON m.id = r.game_mod_id
        WHERE m.game_id = @g
        """;

    private const int FolderColumn = 11;

    public Task<IReadOnlyList<InstallData>> LoadAsync(long gameId, string modRootPath) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = Rows + " AND m.mod_root_path = @path ORDER BY r.position";
        cmd.Parameters.AddWithValue("@g", gameId);
        cmd.Parameters.AddWithValue("@path", modRootPath);
        using var reader = cmd.ExecuteReader();

        var packages = new List<InstallData>();
        while (reader.Read()) packages.Add(Read(reader));
        return (IReadOnlyList<InstallData>)packages;
    });

    public Task<IReadOnlyDictionary<string, IReadOnlyList<InstallData>>> LoadAllAsync(long gameId) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = Rows + " ORDER BY m.id, r.position";
        cmd.Parameters.AddWithValue("@g", gameId);
        using var reader = cmd.ExecuteReader();

        var rows = new List<(string Folder, InstallData Data)>();
        while (reader.Read()) rows.Add((reader.GetString(FolderColumn), Read(reader)));

        return (IReadOnlyDictionary<string, IReadOnlyList<InstallData>>)rows.GroupBy(r => r.Folder)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<InstallData>)g.Select(r => r.Data).ToList());
    });

    private static InstallData Read(SqliteDataReader reader) => new()
    {
        Package = Text(reader, 0) is { } file
            ? new InstallPackage(file, reader.IsDBNull(1) ? null : reader.GetInt64(1), Text(reader, 2), Text(reader, 3))
            : null,
        Origin = Text(reader, 4) is { } source && Text(reader, 5) is { } reference
            ? new ModOrigin(source, reference)
            : null,
        Result = Text(reader, 6) is { } result ? JsonSerializer.Deserialize<List<FileMove>>(result) : null,
        Choices = Text(reader, 7) is { } installer && Text(reader, 8) is { } data
            ? new InstallerChoices(installer, data)
            : null,
        Files = Text(reader, 9) is { } files ? JsonSerializer.Deserialize<List<InstalledFile>>(files) : null,
        InstalledAt = reader.IsDBNull(10) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(10)),
    };

    public IReadOnlyList<StoredMod> ModsOf(long gameId)
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, mod_root_path, name, COALESCE(version, '') FROM game_mods
            WHERE game_id = @g
              AND mod_root_path NOT IN (SELECT folder_path FROM overwrite_folders WHERE game_id = @g)
            ORDER BY id
            """;
        cmd.Parameters.AddWithValue("@g", gameId);
        using var reader = cmd.ExecuteReader();

        var mods = new List<StoredMod>();
        while (reader.Read())
            mods.Add(new StoredMod(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        return mods;
    }

    public IReadOnlyList<InstalledOrigin> OriginsOf(string source)
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT m.game_id, m.mod_root_path, r.reference, r.package_name
            FROM mod_install_data r JOIN game_mods m ON m.id = r.game_mod_id
            WHERE r.position = 0 AND r.source = @source AND r.reference IS NOT NULL
            ORDER BY m.id
            """;
        cmd.Parameters.AddWithValue("@source", source);
        using var reader = cmd.ExecuteReader();

        var origins = new List<InstalledOrigin>();
        while (reader.Read())
            origins.Add(new InstalledOrigin(reader.GetInt64(0), reader.GetString(1),
                new ModOrigin(source, reader.GetString(2)), Text(reader, 3)));
        return origins;
    }

    public Task SetOriginAsync(long gameId, string modRootPath, string md5, ModOrigin origin) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, """
            UPDATE mod_install_data SET source = @source, reference = @reference
            WHERE source IS NULL AND package_md5 = @md5 COLLATE NOCASE AND game_mod_id IN
                (SELECT id FROM game_mods WHERE game_id = @g AND mod_root_path = @path)
            """,
            ("@g", gameId), ("@path", modRootPath), ("@md5", md5),
            ("@source", origin.Source), ("@reference", origin.Reference));
    });

    public Task AdoptAsync(IReadOnlyList<AdoptedOrigin> origins) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        foreach (var (folder, origin, packagePath) in origins)
        {
            var package = string.IsNullOrEmpty(packagePath)
                ? ListedPackage(conn, tx, folder, origin)
                : packagePath;
            var values = new (string, object)[]
            {
                ("@path", folder), ("@source", origin.Source), ("@reference", origin.Reference),
                ("@file", OrNull(Path.GetFileName(package))),
            };

            Db.Execute(conn, tx, """
                INSERT OR IGNORE INTO mod_install_data (game_mod_id, position)
                SELECT id, 0 FROM game_mods WHERE mod_root_path = @path COLLATE NOCASE
                """, values);

            Db.Execute(conn, tx, """
                UPDATE mod_install_data SET source = @source, reference = @reference,
                    package_name = COALESCE(package_name, @file)
                WHERE position = 0 AND source IS NULL AND result IS NULL
                  AND game_mod_id IN (SELECT id FROM game_mods WHERE mod_root_path = @path COLLATE NOCASE)
                """, values);
        }

        tx.Commit();
    });

    /// <summary>The path of the file of this origin in the download list of the mod's game.</summary>
    private static string? ListedPackage(SqliteConnection conn, SqliteTransaction tx, string folder, ModOrigin origin)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT d.file_path FROM downloads d JOIN game_mods m ON m.game_id = d.game_id
            WHERE m.mod_root_path = @path COLLATE NOCASE AND d.source = @source
              AND d.reference = @reference AND d.state = 'Completed'
            """;
        cmd.Parameters.AddWithValue("@path", folder);
        cmd.Parameters.AddWithValue("@source", origin.Source);
        cmd.Parameters.AddWithValue("@reference", origin.Reference);
        return cmd.ExecuteScalar() as string;
    }

    public IReadOnlyList<OwedPackage> PackagesWithoutHashes()
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT m.id, r.position, g.downloads_folder_path, r.package_name
            FROM mod_install_data r
            JOIN game_mods m ON m.id = r.game_mod_id
            JOIN games g ON g.id = m.game_id
            WHERE r.package_name IS NOT NULL AND r.package_sha256 IS NULL AND g.downloads_folder_path <> ''
            ORDER BY m.id
            """;
        using var reader = cmd.ExecuteReader();

        var owed = new List<OwedPackage>();
        while (reader.Read())
            owed.Add(new OwedPackage(reader.GetInt64(0), reader.GetInt32(1), reader.GetString(2),
                Path.GetFileName(reader.GetString(3))));
        return owed;
    }

    public Task SetPackageAsync(long modId, int position, InstallPackage package) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, """
            UPDATE mod_install_data SET package_name = @file, package_size = @size,
                package_sha256 = @sha, package_md5 = @md5
            WHERE game_mod_id = @id AND position = @position AND package_sha256 IS NULL
            """,
            ("@id", modId), ("@position", position), ("@file", package.FileName), ("@size", OrNull(package.Size)),
            ("@sha", OrNull(package.Sha256)), ("@md5", OrNull(package.Md5)));
    });

    private static object OrNull(object? value) => value ?? DBNull.Value;

    private static string? Text(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);
}
