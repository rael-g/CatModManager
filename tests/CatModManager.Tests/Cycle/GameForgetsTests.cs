using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>The game forgets a mod when it is uninstalled or found gone, and at no other time.</summary>
[Integration]
public sealed class GameForgetsTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Forget_" + Guid.NewGuid().ToString("N"));
    private readonly CycleRig _rig;
    private long _profile;

    public GameForgetsTests() => _rig = new CycleRig(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task ARefreshForgetsAModWhoseFolderIsGone()
    {
        var app = await StartAsync(Path.Combine(_rig.Mods, "Water"), Path.Combine(_rig.Mods, "Stone"));
        Directory.Delete(Path.Combine(_rig.Mods, "Water"), true);

        await app.RefreshCommand.ExecuteAsync(null);
        await app.ProfileManager.FinishSavesAsync();

        Assert.Equal(["Stone"], await KnownAsync());
    }

    [AvaloniaFact]
    public async Task UninstallingAModFromOutsideTheModsFolderForgetsIt()
    {
        var outside = Path.Combine(_root, "elsewhere", "Water");
        var app = await StartAsync(Path.Combine(_rig.Mods, "Stone"));
        CycleRig.Write(Path.Combine(outside, "Water.esp"), "Water");
        var water = new Mod("Water", outside, 2);
        app.Library.AllMods.Add(water);
        await app.ProfileManager.SaveProfile();

        Assert.True(await app.RemoveModsAsync([water]));
        await app.ProfileManager.FinishSavesAsync();

        Assert.Equal(["Stone"], await KnownAsync());
        Assert.True(Directory.Exists(outside));
    }

    /// <summary>A profile with no entries of its own is shown every mod the game knows.</summary>
    private async Task<string[]> KnownAsync()
    {
        var fresh = await _rig.Profiles.SaveProfileAsync(new Profile { Name = "Fresh", GameId = CycleRig.GameId });
        return (await _rig.Profiles.LoadProfileAsync(fresh))!.Mods.Select(m => m.Name).Order().ToArray();
    }

    private async Task<MainWindowViewModel> StartAsync(params string[] folders)
    {
        await _rig.CreateGameAsync();
        _profile = Assert.Single(await _rig.Profiles.ListProfilesAsync(CycleRig.GameId)).Id;
        var mods = folders.Select((folder, i) => new Mod(Path.GetFileName(folder), folder, folders.Length - i))
            .ToList();
        foreach (var mod in mods) CycleRig.Write(Path.Combine(mod.ModRootPath, mod.Name + ".esp"), mod.Name);
        await _rig.Profiles.SaveProfileAsync(
            new Profile { Id = _profile, Name = CycleRig.Profile, GameId = CycleRig.GameId, Mods = mods });

        var app = await App.StartAsync(_rig);
        await app.ProfileManager.RefreshListAsync(app.ProfileManager.CurrentProfile?.Id);
        Assert.True(await app.ProfileManager.SwitchToAsync(_profile));
        await app.ProfileManager.FinishSavesAsync();
        return app;
    }
}
