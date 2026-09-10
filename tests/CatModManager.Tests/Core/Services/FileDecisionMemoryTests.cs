using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// The answers that survive the session that gave them, which is the whole point of asking.
/// </summary>
[Integration]
public class FileDecisionMemoryTests : IDisposable
{
    private readonly string                   _dir;
    private readonly SqliteFileDecisionMemory _memory;
    private readonly SqliteGameService        _games;

    public FileDecisionMemoryTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Decisions_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);

        var db = new AppDatabase(new MockCatPathService(_dir));
        _memory = new SqliteFileDecisionMemory(db);
        _games  = new SqliteGameService(db);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task AnAnswerGivenOnceAnswersForever()
    {
        long game = await NewGame();

        await _memory.RememberAsync(game, "d3d11.log", FileDisposition.Discard);

        Assert.Equal(FileDisposition.Discard, (await _memory.LoadAsync(game)).For("d3d11.log"));
    }

    [Fact]
    public async Task DecidingAgainReplacesTheAnswerRatherThanAddingOne()
    {
        long game = await NewGame();

        await _memory.RememberAsync(game, "d3d11.log", FileDisposition.Capture);
        await _memory.RememberAsync(game, "d3d11.log", FileDisposition.Discard);

        var set = await _memory.LoadAsync(game);
        Assert.Equal(FileDisposition.Discard, set.For("d3d11.log"));
        Assert.Single(set.All());
    }

    [Fact]
    public async Task ForgettingAPathSendsItBackToItsAncestor()
    {
        long game = await NewGame();
        await _memory.RememberAsync(game, "enbcache", FileDisposition.Capture);
        await _memory.RememberAsync(game, "enbcache/rebuild.tmp", FileDisposition.Discard);

        await _memory.ForgetAsync(game, "enbcache/rebuild.tmp");

        Assert.Equal(FileDisposition.Capture, (await _memory.LoadAsync(game)).For("enbcache/rebuild.tmp"));
    }

    /// <summary>
    /// Two installations of the same game are two sets of answers. A d3d11.log discarded on one is
    /// not evidence about the other, whose ENB may well be a different one.
    /// </summary>
    [Fact]
    public async Task OneGamesAnswersAreNotAnothers()
    {
        long one = await NewGame("Skyrim");
        long two = await NewGame("Skyrim, again");

        await _memory.RememberAsync(one, "d3d11.log", FileDisposition.Discard);

        Assert.Null((await _memory.LoadAsync(two)).For("d3d11.log"));
    }

    /// <summary>
    /// Answers are the game's, so removing the game removes them — otherwise a game added later
    /// would inherit whatever the last one with that row id had decided.
    /// </summary>
    [Fact]
    public async Task DeletingTheGameTakesItsAnswersWithIt()
    {
        long game = await NewGame();
        await _memory.RememberAsync(game, "d3d11.log", FileDisposition.Discard);

        await _games.DeleteGameAsync(game);

        Assert.Empty((await _memory.LoadAsync(game)).All());
    }

    [Fact]
    public async Task HowThePathWasSpelledWhenDecidedDoesNotMatterLater()
    {
        long game = await NewGame();

        await _memory.RememberAsync(game, @"\enbcache\", FileDisposition.Capture);

        Assert.Equal(FileDisposition.Capture, (await _memory.LoadAsync(game)).For("enbcache/cache_0f2a.bin"));
    }

    private async Task<long> NewGame(string name = "Skyrim") =>
        await _games.SaveGameAsync(new Game
        {
            DisplayName         = name,
            BaseDataPath        = "/games/" + name,
            ModsFolderPath      = "/games/" + name + "/cmm/mods",
            DownloadsFolderPath = "/games/" + name + "/cmm/downloads",
            GameExecutablePath  = "/games/" + name + "/game.exe",
        });
}
