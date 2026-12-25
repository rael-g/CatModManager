using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Imports;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Pictures;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CmmPlugin.FomodInstaller;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CatModManager.Tests.Cycle;

[Integration]
public sealed class RecipeRoundTripTests : IDisposable
{
    private const string Extra = "extra";
    private const string Module = """
        <config><moduleName>Armour</moduleName><installSteps order="Explicit"><installStep name="Look">
          <optionalFileGroups order="Explicit"><group name="Colour" type="SelectExactlyOne"><plugins order="Explicit">
            <plugin name="Red"><description/><files><folder source="red" destination="armour"/></files>
              <typeDescriptor><type name="Optional"/></typeDescriptor></plugin>
            <plugin name="Blue"><description/><files><folder source="blue" destination="armour"/></files>
              <typeDescriptor><type name="Optional"/></typeDescriptor></plugin>
          </plugins></group></optionalFileGroups>
        </installStep></installSteps></config>
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-trip-" + Path.GetRandomFileName());
    private readonly AppSessionState _session = new();

    private string Packages => Path.Combine(_root, "packages");
    private string Saved => Path.Combine(_root, "shared.cmmrecipe");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    private sealed record Side(CycleRig Rig, MainWindowViewModel App, IServiceProvider Services, string Downloads);

    [AvaloniaFact]
    public async Task TheGameMountedFromAnImportIsByteForByteTheOneThatWasExported()
    {
        var a = await StartAsync("a", _session);
        var ui = a.Services.GetRequiredService<UiExtensionHost>();
        ui.RegisterModInstaller(new FomodModInstaller(new SilentLogger(), new LibArchiveExtractor()));
        ui.RegisterModInstaller(new RenamingInstaller());
        await InstallEverythingAsync(a);
        a.Rig.PluginData.For("some.plugin").Set(a.App.ProfileManager.CurrentProfile!.Id, "order", new List<string> { "kept" });
        await ExportAsync(a, _session);
        var exported = await MountedAsync(a);

        // An empty application, with none of the plugins that installed the mods.
        var b = await StartAsync("b", new AppSessionState());
        foreach (var package in Directory.GetFiles(Packages))
            File.Copy(package, Path.Combine(b.Downloads, Path.GetFileName(package)));
        await ImportAsync(b);

        Assert.Equal(exported, await MountedAsync(b));
        Assert.Contains("Data/armour/colour.txt=blue", exported);
        Assert.Contains("Data/renamed-by-plugin.txt=scripted", exported);
        Assert.Contains("extra/two.txt=two", exported);
        Assert.Contains("Data/joined-more.txt=more", exported);
        Assert.Equal(["kept"], b.Rig.PluginData.For("some.plugin").Get<List<string>>(
            b.App.ProfileManager.CurrentProfile!.Id, "order"));
    }

    [AvaloniaFact]
    public async Task ImportingIntoTheSameGameInstallsNothing()
    {
        var a = await StartAsync("a", _session);
        var ui = a.Services.GetRequiredService<UiExtensionHost>();
        ui.RegisterModInstaller(new FomodModInstaller(new SilentLogger(), new LibArchiveExtractor()));
        ui.RegisterModInstaller(new RenamingInstaller());
        await InstallEverythingAsync(a);

        // A mod with no package, and one with no recorded result.
        CycleRig.Write(Path.Combine(a.Rig.Mods, "By Hand", "by-hand.txt"), "hand");
        await _session.RescanModsAction!();
        a.App.Library.AllMods.Single(m => m.Name == "By Hand").IsEnabled = true;
        var store = a.Services.GetRequiredService<IInstallDataStore>();
        var chosen = a.App.Library.AllMods.Single(m => m.Name == "Chosen");
        var data = Assert.Single(await store.LoadAsync(CycleRig.GameId, chosen.ModRootPath));
        await store.SaveAsync(CycleRig.GameId, chosen, data with { Result = null });
        a.App.ProfileManager.AutoSave();
        await a.App.ProfileManager.FinishSavesAsync();

        await ExportAsync(a, _session);
        var mounted = await MountedAsync(a);
        var folders = Directory.GetDirectories(a.Rig.Mods).Order().ToList();

        var profile = await ImportAsync(a);

        Assert.Equal(folders, Directory.GetDirectories(a.Rig.Mods).Order());
        var imported = (await a.Rig.Profiles.LoadProfileAsync(profile))!.Mods.Where(m => m.IsEnabled);
        var had = a.App.Library.AllMods.Where(m => m.IsEnabled);
        Assert.Equal(had.Select(m => (m.Name, m.MountPointId)), imported.Select(m => (m.Name, m.MountPointId)));
        Assert.Equal(mounted, await MountedAsync(a));
    }

    private async Task<Side> StartAsync(string name, AppSessionState session)
    {
        var root = Path.Combine(_root, name);
        var rig = new CycleRig(root);
        await rig.CreateGameAsync();
        IServiceProvider services = null!;
        var app = await App.StartAsync(rig, session, composed: provider => services = provider);

        var downloads = Path.Combine(root, "downloads");
        Directory.CreateDirectory(downloads);
        app.GameConfig.DownloadsFolderPath = downloads;
        app.GameConfig.GameExecutablePath = Path.Combine(rig.GamePath, "Game.exe");
        app.GameConfig.SaveGame!();
        await app.GameManager.SaveCurrentGameAsync();
        return new Side(rig, app, services, downloads);
    }

    /// <summary>A FOMOD, a chosen layout, a package of two mods, a mod of two packages and a plugin's installer.</summary>
    private async Task InstallEverythingAsync(Side a)
    {
        a.App.GameConfig.AddMountPoints([new MountPointDef(Extra, "Extra", "extra")]);
        await a.App.GameManager.SaveCurrentGameAsync();
        a.App.Installer.AskInstallLayout = request => Task.FromResult<InstallLayoutChoice?>(
            request.SuggestedName switch
            {
                "Chosen" => new InstallLayoutChoice("inner", "Chosen"),
                "Pair" => new InstallLayoutChoice(
                    [new InstallRoot("one", "One", CycleRig.MountPointId), new InstallRoot("two", "Two", Extra)],
                    Merge: false),
                _ => new InstallLayoutChoice("", request.SuggestedName),
            });
        a.App.Installer.AskSameName = _ => Task.FromResult(SameNameAnswer.Join);

        await InstallAsync(a, "Armour", new InstallRequest(Pack("Armour",
            ("fomod/ModuleConfig.xml", Module), ("red/colour.txt", "red"), ("blue/colour.txt", "blue")))
        {
            Choices = new FomodPreset
            {
                Steps = [new FomodPresetStep { Name = "Look", Groups =
                    [new FomodPresetGroup { Name = "Colour", Options = [new FomodPresetOption(1, "Blue")] }] }],
            }.ToChoices(),
        });
        await InstallAsync(a, "Chosen", new InstallRequest(Pack("Chosen",
            ("inner/chosen.txt", "chosen"), ("notes.txt", "left out"))));
        await InstallAsync(a, "One", new InstallRequest(Pack("Pair", ("one/one.txt", "one"), ("two/two.txt", "two"))));
        await InstallAsync(a, "Joined", new InstallRequest(Pack("Joined", ("joined.txt", "joined"))));
        await InstallAsync(a, "Joined", new InstallRequest(Pack("Joined-more", ("joined-more.txt", "more")))
        {
            Name = "Joined",
        });
        await InstallAsync(a, "Scripted", new InstallRequest(Pack("Scripted", ("scripted.plugin", "scripted"))));
    }

    private string Pack(string name, params (string Path, string Text)[] files)
    {
        Directory.CreateDirectory(Packages);
        var path = Path.Combine(Packages, name + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(text);
        }
        return path;
    }

    private static async Task InstallAsync(Side side, string name, InstallRequest request)
    {
        await side.App.Installer.InstallAsync(request);
        var mods = side.App.Library.AllMods;
        Assert.True(mods.Any(m => m.Name == name && m.InstallError == null),
            $"{name}: {side.App.Installer.StatusMessage}");
        foreach (var mod in mods) mod.IsEnabled = true;
        side.App.ProfileManager.AutoSave();
        await side.App.ProfileManager.FinishSavesAsync();
    }

    private async Task ExportAsync(Side side, AppSessionState session)
    {
        var exporter = new RecipeExporter(side.Services.GetRequiredService<IInstallDataStore>(), side.Rig.PluginData,
            () => [], side.Rig.Log);
        var draft = await exporter.ExamineAsync(session.ReadProfileSnapshot!()!, default);
        await draft.SaveAsync(Saved, [], default);
    }

    private async Task<long> ImportAsync(Side side)
    {
        using var opened = await side.Services.GetRequiredService<RecipeImport>().OpenAsync(CycleRig.GameId, Saved);
        var profile = await opened!.ImportAsync("Shared", new HashSet<int>(), new Dictionary<int, string>());
        var runner = side.Services.GetRequiredService<ImportRunner>();
        await runner.AdvanceAsync();
        await side.App.ShowImportedAsync(profile);
        return profile;
    }

    /// <summary>Every file of the game with what it holds, as the profile on screen mounts it.</summary>
    private static async Task<List<string>> MountedAsync(Side side)
    {
        var mounted = await side.App.Vfs.MountAsync();
        Assert.True(mounted.IsSuccess, mounted.ErrorMessage);
        var files = Directory.EnumerateFiles(side.Rig.GamePath, "*", SearchOption.AllDirectories)
            .Select(f => $"{Path.GetRelativePath(side.Rig.GamePath, f).Replace('\\', '/')}=" +
                         Convert.ToHexString(File.ReadAllBytes(f)))
            .Order(StringComparer.Ordinal)
            .Select(line =>
            {
                var at = line.LastIndexOf('=');
                return line[..(at + 1)] + System.Text.Encoding.UTF8.GetString(Convert.FromHexString(line[(at + 1)..]));
            })
            .ToList();
        Assert.True((await side.App.Vfs.UnmountAsync()).IsSuccess);
        return files;
    }

    /// <summary>An installer of a plugin, which gives its file another name.</summary>
    private sealed class RenamingInstaller : IModInstaller
    {
        public string Name => "renaming";
        public bool CanInstall(string archivePath) => Path.GetFileName(archivePath) == "Scripted.zip";

        public Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx)
        {
            var mapping = new FileMapping { { "scripted.plugin", "renamed-by-plugin.txt" } };
            return Task.FromResult(InstallResult.Success(mapping));
        }
    }
}
