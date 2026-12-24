using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>A scan of the mods folder never costs a mod that is still installed, or its data.</summary>
[Integration]
public sealed class ModsAtRiskTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Risk_" + Guid.NewGuid().ToString("N"));
    private readonly CycleRig _rig;
    private readonly SqliteInstallDataStore _store;
    private long _profile;

    public ModsAtRiskTests()
    {
        _rig = new CycleRig(_root);
        _store = new SqliteInstallDataStore(new AppDatabase(new TempPathService(_rig.AppData)));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task ARefreshThatAddsAModKeepTheInstallDataOfTheRest()
    {
        var app = await StartAsync();
        CycleRig.Write(Path.Combine(PathOf("Dropped"), "Dropped.esp"), "dropped");

        await app.RefreshCommand.ExecuteAsync(null);
        await app.ProfileManager.FinishSavesAsync();

        foreach (var name in new[] { "Water", "Stone" })
            Assert.NotEmpty(await _store.LoadAsync(CycleRig.GameId, PathOf(name)));
    }

    [AvaloniaFact]
    public async Task RefreshRemovesNothingAndSavingKeepTheInstallData()
    {
        var app = await StartAsync();
        EmptyTheModsFolder();

        await app.RefreshCommand.ExecuteAsync(null);

        Assert.Contains("empty", app.StatusMessage);
        Assert.Contains(_rig.Mods, File.ReadAllText(Path.Combine(_root, "cmm.log")));
        await app.ProfileManager.SaveProfile();
        await AssertNothingWasLostAsync(app);
    }

    [AvaloniaFact]
    public async Task TheScanAfterAProfileLoadsRemovesNothing()
    {
        var app = await StartAsync();
        var other = await _rig.Profiles.SaveProfileAsync(new Profile { Name = "Other", GameId = CycleRig.GameId });
        await app.ProfileManager.RefreshListAsync(_profile);
        EmptyTheModsFolder();

        Assert.True(await app.ProfileManager.SwitchToAsync(other));
        await app.ProfileManager.SaveProfile();

        await AssertNothingWasLostAsync(app);
    }

    /// <summary>The unmount puts what it captured into the mods folder, so it is not bare by then.</summary>
    [AvaloniaFact]
    public async Task TheScanAfterAnUnmountRemovesNothing()
    {
        const string written = "written-by-the-game.sav";
        var app = await StartAsync();
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        EmptyTheModsFolder();
        await _rig.Decisions.RememberAsync(CycleRig.GameId, written, FileDisposition.Capture);
        CycleRig.Write(Path.Combine(_rig.Data, written), "save");

        Assert.True((await app.Vfs.UnmountAsync()).IsSuccess);
        await app.ProfileManager.FinishSavesAsync();

        Assert.True(File.Exists(Path.Combine(_rig.Capture, written)));
        Assert.Contains(app.Library.AllMods, m => m.IsOverwrite && m.ModRootPath == _rig.Capture);
        await AssertNothingWasLostAsync(app);
    }

    [AvaloniaFact]
    public async Task AFolderThatCannotBeReadRemovesNothing()
    {
        if (OperatingSystem.IsWindows()) return;
        var app = await StartAsync();
        var mode = File.GetUnixFileMode(_rig.Mods);
        File.SetUnixFileMode(_rig.Mods, UnixFileMode.None);

        try { await app.RefreshCommand.ExecuteAsync(null); }
        finally { File.SetUnixFileMode(_rig.Mods, mode); }

        Assert.Contains("could not be read", app.StatusMessage);
        await app.ProfileManager.SaveProfile();
        await AssertNothingWasLostAsync(app);
    }

    [AvaloniaFact]
    public async Task AModBeingUpdatedIsSavedWithItsPlaceAndState()
    {
        var management = Gated();
        var app = await StartAsync(management);
        var source = Path.Combine(_root, "sources", "newer");
        CycleRig.Write(Path.Combine(source, "newer.esp"), "newer");

        var updating = app.Installer.InstallAsync(new InstallRequest(source) { FolderToUpdate = PathOf("Water") });
        await management.Reached;
        await app.ProfileManager.SaveProfile();

        try { await AssertNothingWasLostAsync(app); }
        finally { management.Release(); }
        await updating;
    }

    [AvaloniaFact]
    public async Task ANewInstallThatHasNotFinishedIsLeftOutOfWhatIsSaved()
    {
        var management = Gated();
        var app = await StartAsync(management);
        var source = Path.Combine(_root, "sources", "Smoke");
        CycleRig.Write(Path.Combine(source, "smoke.esp"), "smoke");

        var installing = app.Installer.InstallModAtMountPointAsync(source, null);
        await management.Reached;
        await app.ProfileManager.SaveProfile();
        var saved = (await _rig.Profiles.LoadProfileAsync(_profile))!.Mods.Select(m => m.Name).ToList();
        management.Release();
        await installing;

        Assert.Equal(["Water", "Stone"], saved);
    }

    private GatedModManagementService Gated() => new(
        new ModManagementService(new PhysicalFileService(), _rig.Log, new LibArchiveExtractor()));

    private string PathOf(string mod) => Path.Combine(_rig.Mods, mod);

    private void EmptyTheModsFolder()
    {
        foreach (var folder in Directory.GetDirectories(_rig.Mods)) Directory.Delete(folder, true);
    }

    /// <summary>The application, open on a profile with two mods installed from a package.</summary>
    private async Task<MainWindowViewModel> StartAsync(IModManagementService? management = null)
    {
        await _rig.CreateGameAsync();
        _profile = Assert.Single(await _rig.Profiles.ListProfilesAsync(CycleRig.GameId)).Id;

        var mods = new[] { "Water", "Stone" }.Select((name, i) => new Mod(name, PathOf(name), 1 - i)).ToList();
        foreach (var mod in mods) CycleRig.Write(Path.Combine(mod.ModRootPath, mod.Name + ".esp"), mod.Name);
        await _rig.Profiles.SaveProfileAsync(
            new Profile { Id = _profile, Name = CycleRig.Profile, GameId = CycleRig.GameId, Mods = mods });
        foreach (var mod in mods)
            await _store.SaveAsync(CycleRig.GameId, mod,
                new InstallData { Package = new InstallPackage(mod.Name + ".zip") });

        var app = await App.StartAsync(_rig, management: management);
        await app.ProfileManager.RefreshListAsync(app.ProfileManager.CurrentProfile?.Id);
        Assert.True(await app.ProfileManager.SwitchToAsync(_profile));
        await app.ProfileManager.FinishSavesAsync();
        return app;
    }

    private async Task AssertNothingWasLostAsync(MainWindowViewModel app)
    {
        Assert.Equal(["Water", "Stone"], app.Library.AllMods.Where(m => !m.IsOverwrite).Select(m => m.Name));

        var saved = (await _rig.Profiles.LoadProfileAsync(_profile))!.Mods
            .Where(m => m.ModRootPath != _rig.Capture).ToList();
        Assert.Equal([("Water", true), ("Stone", true)], saved.Select(m => (m.Name, m.IsEnabled)));

        foreach (var name in new[] { "Water", "Stone" })
            Assert.NotEmpty(await _store.LoadAsync(CycleRig.GameId, PathOf(name)));
    }
}
