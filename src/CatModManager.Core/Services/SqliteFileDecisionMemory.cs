using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>Decisions in cmm.db. See <see cref="IFileDecisionMemory"/> for why they are the game's.</summary>
public class SqliteFileDecisionMemory : IFileDecisionMemory
{
    private readonly AppDatabase _db;

    public SqliteFileDecisionMemory(AppDatabase db) => _db = db;

    public Task<FileDecisionSet> LoadAsync(long gameId) => Task.Run(() =>
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = "SELECT rel_path, disposition FROM file_decisions WHERE game_id = @game";
        cmd.Parameters.AddWithValue("@game", gameId);

        var decisions = new List<FileDecision>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            // A disposition this build does not know is one a later build wrote. Skipping it leaves
            // the path undecided, which is the only reading that touches nothing.
            if (Enum.TryParse<FileDisposition>(reader.GetString(1), out var disposition))
                decisions.Add(new FileDecision(reader.GetString(0), disposition));
        }

        return new FileDecisionSet(decisions);
    });

    public Task RememberAsync(long gameId, string relPath, FileDisposition disposition) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, """
            INSERT INTO file_decisions (game_id, rel_path, disposition, decided_at)
            VALUES (@game, @path, @disposition, @at)
            ON CONFLICT(game_id, rel_path)
            DO UPDATE SET disposition = @disposition, decided_at = @at
            """,
            ("@game", gameId), ("@path", FileDecisionSet.Normalize(relPath)),
            ("@disposition", disposition.ToString()), ("@at", DateTime.UtcNow.ToString("O")));
    });

    public Task ForgetAsync(long gameId, string relPath) => Task.Run(() =>
    {
        using var conn = _db.Open();
        Db.Execute(conn, null,
            "DELETE FROM file_decisions WHERE game_id = @game AND rel_path = @path",
            ("@game", gameId), ("@path", FileDecisionSet.Normalize(relPath)));
    });
}
