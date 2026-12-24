using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>A scan of a mods folder says nothing about a game or profile opened since it began.</summary>
[Integration]
public sealed class StaleScanTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Scan_" + Guid.NewGuid().ToString("N"));

    private CycleRig _rig = null!;
    private GatedModScanner _scanner = null!;
    private MainWindowViewModel _app = null!;

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task AScanStillRunningWhenTheGameChangesIsDiscarded()
    {
        await StartAsync();
        var game = await _rig.CreateOtherGameAsync();
        var theirs = await _rig.Profiles.SaveProfileAsync(new Profile
        {
            Name = "Theirs", GameId = game,
            Mods = [new Mod("Elsewhere", Path.Combine(_root, "elsewhere"), 0)],
        });
        await _app.GameManager.RefreshListAsync(CycleRig.GameId);

        _scanner.HoldNext();
        var scanning = _app.RefreshCommand.ExecuteAsync(null);
        Assert.True(await _app.GameManager.SwitchToAsync(game));
        _scanner.Release();
        await scanning;
        await _app.ProfileManager.SaveProfile();

        Assert.Equal(["Elsewhere"], await EnabledAsync(theirs));
        Assert.Equal(["Elsewhere"], _app.Library.AllMods.Select(m => m.Name));
    }

    /// <summary>The settings dialog scans the folder chosen, asks, and only then applies.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AScanForTheSettingsDialogIsDiscardedWhenTheProfileChanges(bool whileItRuns)
    {
        await StartAsync();
        var other = await _rig.Profiles.SaveProfileAsync(new Profile
        {
            Name = "Other", GameId = CycleRig.GameId,
            Mods = [new Mod("Water", Path.Combine(_rig.Mods, "Water"), 0)],
        });
        await _app.ProfileManager.RefreshListAsync(_app.ProfileManager.CurrentProfile!.Id);
        var chosen = Directory.CreateDirectory(Path.Combine(_root, "chosen")).FullName;

        if (whileItRuns) _scanner.HoldNext();
        var scanning = _app.ScanModsFolderAsync(chosen);
        if (!whileItRuns) await scanning;
        Assert.True(await _app.ProfileManager.SwitchToAsync(other));
        _scanner.Release();
        _app.ApplyModFolderScan((await scanning)!.Value);
        await _app.ProfileManager.SaveProfile();

        Assert.Equal(["Water"], await EnabledAsync(other));
        Assert.Equal(["Water"], _app.Library.AllMods.Where(m => m.IsEnabled).Select(m => m.Name));
    }

    private async Task StartAsync()
    {
        _rig = new CycleRig(_root);
        await _rig.CreateGameAsync();
        var folder = Path.Combine(_rig.Mods, "Water");
        CycleRig.Write(Path.Combine(folder, "water.esp"), "water");
        var profile = Assert.Single(await _rig.Profiles.ListProfilesAsync(CycleRig.GameId));
        await _rig.Profiles.SaveProfileAsync(new Profile
        {
            Id = profile.Id, Name = CycleRig.Profile, GameId = CycleRig.GameId,
            Mods = [new Mod("Water", folder, 0)],
        });

        _scanner = new GatedModScanner(new LocalModScanner(new PhysicalFileService()));
        _app = await App.StartAsync(_rig, scanner: _scanner);
    }

    private async Task<string[]> EnabledAsync(long profile) =>
        (await _rig.Profiles.LoadProfileAsync(profile))!.Mods.Where(m => m.IsEnabled).Select(m => m.Name).ToArray();
}
