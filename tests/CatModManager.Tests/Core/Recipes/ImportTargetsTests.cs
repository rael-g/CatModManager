using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

[Integration]
public sealed class ImportTargetsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-target-" + Path.GetRandomFileName());

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public async Task TheTargetHasTheModsOfTheGameAndTheDownloadsThatMayBeAsked()
    {
        var database = new AppDatabase(new TempPathService(_root));
        var games = new SqliteGameService(database);
        var store = new SqliteInstallDataStore(database);
        var overwrites = new SqliteOverwriteRegistry(database);

        var downloads = Directory.CreateDirectory(Path.Combine(_root, "downloads")).FullName;
        File.WriteAllText(Path.Combine(downloads, "asked.7z"), "abc");
        File.WriteAllText(Path.Combine(downloads, "other.7z"), "abcdef");
        File.WriteAllText(Path.Combine(downloads, "half.part"), "abc");

        var game = new Game
        {
            DisplayName = "Game", BaseDataPath = _root, DownloadsFolderPath = downloads,
            GameExecutablePath = Path.Combine(_root, "Game.exe"), GameSupportId = "skyrim",
            UserMountPoints = [new MountPointDef("extra", "Extra", "Mods")],
        };
        game.Id = await games.SaveGameAsync(game);

        var data = new InstallData { Package = new InstallPackage("sword.7z", 3, "aa", "bb") };
        await store.SaveAsync(game.Id, new Mod("Sword", Path.Combine(_root, "mods", "Sword"), 0, version: "2"), data);
        var captured = Path.Combine(_root, "mods", "Captured");
        await store.SaveAsync(game.Id, new Mod("Captured", captured, 0), new InstallData());
        await overwrites.RegisterAsync(game.Id, captured, "default");

        var support = Substitute.For<IGameSupport>();
        support.GameId.Returns("skyrim");
        support.NexusDomain.Returns("skyrimdomain");
        support.GameDefinedMountPoints.Returns([new MountPointDef("default", "Data", "Data", true)]);
        var supports = Substitute.For<IGameSupportService>();
        supports.GetSupportById("skyrim").Returns(support);

        var md5 = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes("abc")));
        var recipe = new Recipe
        {
            Mods = [new RecipeMod { Name = "a", Packages = [new() { File = new("a.7z", 3, Md5: md5) }] }],
        };

        var target = await new ImportTargets(store, new PackageHasher(database), supports)
            .ReadAsync(game, recipe, [new FakeSource("nexus")], ["CmmPlugin.BethesdaTools"]);

        Assert.Equal(("skyrim", "skyrimdomain"), (target.Definition, target.NexusDomain));
        Assert.Equal(["default", "extra"], target.MountPoints.Select(mp => mp.Id));
        var mod = Assert.Single(target.Mods);
        Assert.Equal(("Sword", "2", "sword.7z"), (mod.Name, mod.Version, mod.Packages[0].File!.Name));
        var download = Assert.Single(target.Downloads);
        Assert.Equal((Path.Combine(downloads, "asked.7z"), md5), (download.Path, download.Md5));
        Assert.Equal(["nexus"], target.Sources);
        Assert.Equal(["CmmPlugin.BethesdaTools"], target.Plugins);

        var picked = new FakeSource { ListFor = (domain, its) => domain == "picked" && its.DefinitionId == "skyrim" };
        var list = new Recipe { Game = new RecipeGame(null, "", "picked") };
        var read = await new ImportTargets(store, new PackageHasher(database), supports)
            .ReadAsync(game, list, [new FakeSource("silent"), picked], []);

        Assert.Empty(ImportPlan.For(list, read).Mods);
    }
}
