using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

[Integration]
public sealed class InstallDataStoreTests : IDisposable
{
    private const long Game = 1;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-install-data-" + Path.GetRandomFileName());
    private readonly SqliteProfileService _profiles;
    private readonly SqliteGameService _games;
    private readonly SqliteInstallDataStore _store;

    private static readonly InstallData Whole = new()
    {
        Package = new InstallPackage("sword.7z", 12, "aa", "bb"),
        Origin = new ModOrigin("fake", "sword/1"),
        Result = [new FileMove(@"a\b.dds", "b.dds"), new FileMove("c", "")],
        Choices = new InstallerChoices("fomod", "{}"),
    };

    public InstallDataStoreTests()
    {
        var database = new AppDatabase(new TempPathService(_root));
        _profiles = new SqliteProfileService(database);
        _games = new SqliteGameService(database);
        _store = new SqliteInstallDataStore(database);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private async Task<Mod> AGameWithAModAsync()
    {
        await _games.SaveGameAsync(new Game { DisplayName = "Game" });
        var mod = new Mod("Sword", Path.Combine(_root, "mods", "Sword"), 0);
        await _store.SaveAsync(Game, mod, Whole);
        return mod;
    }

    [Fact]
    public async Task InstallDataComesBackAsItWasSaved()
    {
        var mod = await AGameWithAModAsync();

        var loaded = Assert.Single(await _store.LoadAsync(Game, mod.ModRootPath));

        Assert.Equal(Whole.Package, loaded.Package);
        Assert.Equal(Whole.Origin, loaded.Origin);
        Assert.Equal(Whole.Result, loaded.Result);
        Assert.Equal(Whole.Choices, loaded.Choices);
    }

    [Fact]
    public async Task PackagesStayInTheOrderTheyWereInstalledUntilOneReplacesThemAll()
    {
        var mod = await AGameWithAModAsync();
        var second = new InstallData
        {
            Package = new InstallPackage("patch.7z"),
            Files = [new InstalledFile("a.esp", 2, 3)],
            InstalledAt = DateTimeOffset.FromUnixTimeMilliseconds(5),
        };

        await _store.AppendAsync(Game, mod, second);

        var both = await _store.LoadAsync(Game, mod.ModRootPath);
        Assert.Equal([Whole.Package, second.Package], both.Select(d => d.Package));
        Assert.Equal(second.Files, both[1].Files);
        Assert.Equal(second.InstalledAt, both[1].InstalledAt);

        await _store.SaveAsync(Game, mod, second);

        Assert.Equal(second.Package, Assert.Single(await _store.LoadAsync(Game, mod.ModRootPath)).Package);
    }

    [Fact]
    public async Task SavingAProfileThatListsTheModKeepsTheInstallData()
    {
        var mod = await AGameWithAModAsync();

        var profile = new Profile { Name = "One", GameId = Game, Mods = [mod] };
        await _profiles.SaveProfileAsync(profile);
        await _profiles.SaveProfileAsync(profile);

        Assert.NotEmpty(await _store.LoadAsync(Game, mod.ModRootPath));
    }

    [Fact]
    public async Task UninstallingTheModDeletesItsInstallData()
    {
        var mod = await AGameWithAModAsync();

        await _profiles.UninstallModAsync(Game, mod.ModRootPath);

        Assert.Empty(await _store.LoadAsync(Game, mod.ModRootPath));
    }

    [Theory]
    [InlineData("s", "m", "S", "other", true)]
    [InlineData("s", "m", "t", "m", false)]
    [InlineData(null, "M", "t", "m", true)]
    [InlineData(null, null, "t", "m", false)]
    public void PackagesAreTheSameBySha256WhenBothHaveItAndByMd5Otherwise(
        string? sha, string? md5, string? otherSha, string? otherMd5, bool same)
    {
        var one = new InstallPackage("a", 1, sha, md5);

        Assert.Equal(same, one.SameAs(new InstallPackage("b", 1, otherSha, otherMd5)));
    }
}
