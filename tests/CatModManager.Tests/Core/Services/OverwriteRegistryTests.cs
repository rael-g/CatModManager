using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// A capture folder is found by scanning the mods library, and a scan sees names and paths. Which
/// mount point the folder captures out of is known where it is filled, not where it is found, so it
/// is written down at capture time and read back here.
/// </summary>
[Integration]
public class OverwriteRegistryTests : IDisposable
{
    private readonly string                  _dir;
    private readonly SqliteOverwriteRegistry _registry;
    private readonly SqliteGameService       _games;

    public OverwriteRegistryTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Overwrites_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);

        var db = new AppDatabase(new MockCatPathService(_dir));
        _registry = new SqliteOverwriteRegistry(db);
        _games    = new SqliteGameService(db);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task AFolderComesBackKnowingWhereItCapturedFrom()
    {
        long game = await NewGame();

        await _registry.RegisterAsync(game, 1, "/mods/kept", "data");

        Assert.Equal("data", (await _registry.LoadAsync(game))[ModFolderReconciler.PathKey("/mods/kept")]);
    }

    [Fact]
    public async Task AFolderNobodyRegisteredIsNotInThere()
    {
        long game = await NewGame();

        Assert.Empty(await _registry.LoadAsync(game));
    }

    [Fact]
    public async Task RegisteringTheSameFolderAgainMovesItRatherThanDuplicatingIt()
    {
        long game = await NewGame();

        await _registry.RegisterAsync(game, 1, "/mods/kept", "data");
        await _registry.RegisterAsync(game, 1, "/mods/kept", "root");

        var folders = await _registry.LoadAsync(game);
        Assert.Single(folders);
        Assert.Equal("root", folders[ModFolderReconciler.PathKey("/mods/kept")]);
    }

    /// <summary>
    /// Two installations of the same game share a mods library often enough. One's capture folder is
    /// not the other's.
    /// </summary>
    [Fact]
    public async Task OneInstallationDoesNotSeeAnothersFolders()
    {
        long skyrim = await NewGame();
        long fallout = await NewGame("Fallout");

        await _registry.RegisterAsync(skyrim, 1, "/mods/kept", "data");

        Assert.Empty(await _registry.LoadAsync(fallout));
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
