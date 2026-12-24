using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>Mods installed before their install data was kept.</summary>
[Integration]
public sealed class ModOriginsTests : IDisposable
{
    private const long Game = 1;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-origins-" + Path.GetRandomFileName());
    private readonly AppDatabase _database;
    private readonly SqliteInstallDataStore _store;
    private readonly SqliteProfileService _profiles;
    private readonly ModOrigins _origins;
    private readonly ModOrigin _origin = new("fake", "sword/1");

    private string Downloads => Path.Combine(_root, "downloads");
    private string Folder => Path.Combine(_root, "mods", "Sword");

    public ModOriginsTests()
    {
        Directory.CreateDirectory(Downloads);
        _database = new AppDatabase(new TempPathService(_root));
        _store = new SqliteInstallDataStore(_database);
        _profiles = new SqliteProfileService(_database);
        _origins = new ModOrigins(_store, new PackageHasher(_database), new MockLogService());
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private async Task AnInstalledModAsync()
    {
        await new SqliteGameService(_database).SaveGameAsync(
            new Game { DisplayName = "Game", DownloadsFolderPath = Downloads });
        var mods = new[] { new Mod("Sword", Folder, 0) };
        await _profiles.SaveProfileAsync(new Profile { Name = "One", GameId = Game, Mods = [.. mods] });
        await _profiles.SaveProfileAsync(new Profile { Name = "Two", GameId = Game, Mods = [.. mods] });
    }

    private async Task<string> APackageAsync()
    {
        var path = Path.Combine(Downloads, "sword.7z");
        await File.WriteAllTextAsync(path, "the sword");
        return path;
    }

    private async Task<InstallPackage?> AdoptedPackageAsync(string? packagePath)
    {
        await _origins.Adopt([new AdoptedOrigin(Folder, _origin, packagePath)]);
        await _origins.HashOwedPackagesAsync();
        return Assert.Single(await _store.LoadAsync(Game, Folder)).Package;
    }

    [Fact]
    public async Task AModInTwoProfilesIsOneModWithOneOrigin()
    {
        await AnInstalledModAsync();

        await _origins.Adopt([new AdoptedOrigin(Folder.ToUpperInvariant(), _origin, null)]);

        var installed = Assert.Single(_origins.From("fake"));
        Assert.Equal((Game, Folder, _origin), (installed.GameId, installed.ModFolder, installed.Origin));
        Assert.Null(Assert.Single(await _store.LoadAsync(Game, Folder)).Result);
    }

    [Fact]
    public async Task APackageStillInTheDownloadsFolderIsHashed()
    {
        await AnInstalledModAsync();
        var path = await APackageAsync();

        var package = await AdoptedPackageAsync(path);

        Assert.Equal(await new PackageHasher(_database).IdentifyAsync(path), package);
    }

    [Fact]
    public async Task APackageThatIsGoneKeepsOnlyItsName()
    {
        await AnInstalledModAsync();

        var package = await AdoptedPackageAsync(Path.Combine(Downloads, "gone.7z"));

        Assert.Equal(new InstallPackage("gone.7z"), package);
    }

    [Fact]
    public async Task TheDownloadListNamesThePackageThePluginDidNot()
    {
        await AnInstalledModAsync();
        new SqliteDownloadStore(_database).Save(new DownloadRecord
        {
            GameId = Game, Source = _origin.Source, Reference = _origin.Reference,
            FilePath = await APackageAsync(), State = DownloadState.Completed, AddedAt = DateTime.UnixEpoch,
        });

        var package = await AdoptedPackageAsync(packagePath: null);

        Assert.Equal("sword.7z", package!.FileName);
        Assert.NotNull(package.Sha256);
    }

    [Fact]
    public async Task AnOriginAlreadyKnownStaysAndAFolderThatIsNoModIsIgnored()
    {
        await AnInstalledModAsync();
        await _origins.Adopt([new AdoptedOrigin(Folder, _origin, null)]);

        await _origins.Adopt(
        [
            new AdoptedOrigin(Folder, new ModOrigin("fake", "other"), null),
            new AdoptedOrigin(Path.Combine(_root, "nothing"), _origin, null),
        ]);

        Assert.Equal(_origin, Assert.Single(_origins.From("fake")).Origin);
    }

    [Fact]
    public async Task UninstallingTheModForgetsItsOrigin()
    {
        await AnInstalledModAsync();
        await _origins.Adopt([new AdoptedOrigin(Folder, _origin, null)]);

        await _profiles.UninstallModAsync(Game, Folder);

        Assert.Empty(_origins.From("fake"));
    }
}
