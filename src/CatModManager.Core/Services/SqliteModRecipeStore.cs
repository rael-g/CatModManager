using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Services;

public sealed class SqliteModRecipeStore : IModRecipeStore
{
    private readonly AppDatabase _db;

    public SqliteModRecipeStore(AppDatabase db) => _db = db;

    public Task SaveAsync(long gameId, Mod mod, ModRecipe recipe) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var tx   = conn.BeginTransaction();

        Db.Execute(conn, tx, """
            INSERT OR IGNORE INTO game_mods (game_id, mod_root_path, name, category, version)
            VALUES (@g, @path, @name, @cat, @ver)
            """,
            ("@g", gameId), ("@path", mod.ModRootPath), ("@name", mod.Name),
            ("@cat", mod.Group), ("@ver", mod.Version));

        Db.Execute(conn, tx, """
            INSERT OR REPLACE INTO mod_recipes (game_mod_id, package_name, package_size, package_sha256,
                                                package_md5, source, reference, result, installer, choices)
            SELECT id, @file, @size, @sha, @md5, @source, @reference, @result, @installer, @choices
            FROM game_mods WHERE game_id = @g AND mod_root_path = @path
            """,
            ("@g", gameId), ("@path", mod.ModRootPath),
            ("@file", OrNull(recipe.Package?.FileName)), ("@size", OrNull(recipe.Package?.Size)),
            ("@sha", OrNull(recipe.Package?.Sha256)), ("@md5", OrNull(recipe.Package?.Md5)),
            ("@source", OrNull(recipe.Origin?.Source)), ("@reference", OrNull(recipe.Origin?.Reference)),
            ("@result", recipe.Result == null ? DBNull.Value : JsonSerializer.Serialize(recipe.Result)),
            ("@installer", OrNull(recipe.Choices?.Installer)), ("@choices", OrNull(recipe.Choices?.Data)));

        tx.Commit();
    });

    public Task<ModRecipe?> LoadAsync(long gameId, string modRootPath) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.package_name, r.package_size, r.package_sha256, r.package_md5,
                   r.source, r.reference, r.result, r.installer, r.choices
            FROM mod_recipes r JOIN game_mods m ON m.id = r.game_mod_id
            WHERE m.game_id = @g AND m.mod_root_path = @path
            """;
        cmd.Parameters.AddWithValue("@g", gameId);
        cmd.Parameters.AddWithValue("@path", modRootPath);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;

        return new ModRecipe
        {
            Package = Text(reader, 0) is { } file
                ? new RecipePackage(file, reader.IsDBNull(1) ? null : reader.GetInt64(1), Text(reader, 2), Text(reader, 3))
                : null,
            Origin = Text(reader, 4) is { } source && Text(reader, 5) is { } reference
                ? new ModOrigin(source, reference)
                : null,
            Result = Text(reader, 6) is { } result ? JsonSerializer.Deserialize<List<FileMove>>(result) : null,
            Choices = Text(reader, 7) is { } installer && Text(reader, 8) is { } data
                ? new InstallerChoices(installer, data)
                : null,
        };
    });

    private static object OrNull(object? value) => value ?? DBNull.Value;

    private static string? Text(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);
}
