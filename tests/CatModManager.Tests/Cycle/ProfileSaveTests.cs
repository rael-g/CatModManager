using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>A save writes the list it was asked about into the profile that list belongs to.</summary>
[Integration]
public sealed class ProfileSaveTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Saves_" + Guid.NewGuid().ToString("N"));

    private CycleRig _rig = null!;
    private GatedProfileService _profiles = null!;
    private MainWindowViewModel _app = null!;
    private long _shown;
    private long _other;

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task QueuedSavesDoNotFollowASwitch()
    {
        await StartAsync();

        _profiles.HoldSaves();
        var first = _app.ProfileManager.SaveProfile();
        var second = _app.ProfileManager.SaveProfile();
        var switched = _app.ProfileManager.SwitchToAsync(_other);
        _profiles.ReleaseSaves();
        await Task.WhenAll(first, second, switched);

        await AssertEachKeptItsOwnAsync();
    }

    [AvaloniaFact]
    public async Task QueuedSavesDoNotFollowTheSelectionOnScreen()
    {
        await StartAsync();
        var loaded = NextLoad();

        _profiles.HoldSaves();
        var first = _app.ProfileManager.SaveProfile();
        var second = _app.ProfileManager.SaveProfile();
        _app.ProfileManager.CurrentProfile = _app.ProfileManager.AvailableProfiles.Single(p => p.Id == _other);
        _profiles.ReleaseSaves();
        await Task.WhenAll(first, second, loaded);

        await AssertEachKeptItsOwnAsync();
    }

    [AvaloniaFact]
    public async Task AChangeMadeJustBeforeASwitchIsInTheOldProfile()
    {
        await StartAsync();

        _profiles.HoldSaves();
        var earlier = _app.ProfileManager.SaveProfile();
        RemoveTheMod();
        var switched = _app.ProfileManager.SwitchToAsync(_other);
        Assert.False(switched.IsCompleted, "The switch did not wait for the saves.");
        _profiles.ReleaseSaves();
        await Task.WhenAll(earlier, switched);

        Assert.Empty(await EnabledAsync(_shown));
        Assert.Equal(["Fire"], await EnabledAsync(_other));
    }

    [AvaloniaFact]
    public async Task NothingAskedWhileAProfileLoadsIsSavedUnderIt()
    {
        await StartAsync();

        _profiles.HoldLoads();
        var switched = _app.ProfileManager.SwitchToAsync(_other);
        var asked = _app.ProfileManager.SaveProfile();
        _profiles.ReleaseLoads();
        await Task.WhenAll(asked, switched);
        await _app.ProfileManager.SaveProfile();

        await AssertEachKeptItsOwnAsync();
    }

    [AvaloniaFact]
    public async Task AChangeOfGameKeepsEachListWhereItWas()
    {
        await StartAsync();
        var game = await _rig.CreateOtherGameAsync();
        var theirs = await _rig.Profiles.SaveProfileAsync(new Profile { Name = "Theirs", GameId = game });
        await _app.GameManager.RefreshListAsync(CycleRig.GameId);

        _profiles.HoldSaves();
        var earlier = _app.ProfileManager.SaveProfile();
        RemoveTheMod();
        _profiles.HoldLoads();
        var listed = new TaskCompletionSource();
        _app.ProfileManager.AvailableProfiles.CollectionChanged += (_, _) =>
        {
            if (_app.ProfileManager.AvailableProfiles.Any(x => x.Id == theirs)) listed.TrySetResult();
        };
        var switched = _app.GameManager.SwitchToAsync(game);
        await listed.Task;
        var asked = _app.ProfileManager.SaveProfile();
        _profiles.ReleaseSaves();
        _profiles.ReleaseLoads();
        await Task.WhenAll(earlier, asked, switched);
        await _app.ProfileManager.SaveProfile();

        Assert.Empty(await EnabledAsync(_shown));
        Assert.Contains(await _rig.Profiles.ListProfilesAsync(CycleRig.GameId), p => p.Id == _shown);
        Assert.Empty(await EnabledAsync(theirs));
    }

    [AvaloniaFact]
    public async Task DeletingAProfileWithASaveWaitingLeavesItDeleted()
    {
        await StartAsync();

        _profiles.HoldSaves();
        var first = _app.ProfileManager.SaveProfile();
        var second = _app.ProfileManager.SaveProfile();
        var deleted = _app.ProfileManager.DeleteProfile();
        _profiles.ReleaseSaves();
        await Task.WhenAll(first, second, deleted);

        Assert.Equal(_other, Assert.Single(await _rig.Profiles.ListProfilesAsync(CycleRig.GameId)).Id);
        Assert.Equal(["Fire"], await EnabledAsync(_other));
        Assert.DoesNotContain("Could not", File.ReadAllText(Path.Combine(_root, "cmm.log")));
    }

    [AvaloniaFact]
    public async Task ASaveWaitingForAProfileDeletedMeanwhileIsDropped()
    {
        await StartAsync();

        _profiles.HoldSaves();
        var first = _app.ProfileManager.SaveProfile();
        var second = _app.ProfileManager.SaveProfile();
        await _rig.Profiles.DeleteProfileAsync(_shown);
        _profiles.ReleaseSaves();
        await Task.WhenAll(first, second);

        Assert.DoesNotContain(await _rig.Profiles.ListAllProfilesAsync(), p => p.Id == _shown);
        Assert.DoesNotContain("Could not", File.ReadAllText(Path.Combine(_root, "cmm.log")));
    }

    [AvaloniaFact]
    public async Task ClosingWaitsForTheSavesAlreadyAsked()
    {
        await StartAsync();
        Assert.Equal(TimeSpan.FromSeconds(10), _app.SaveLimitOnClose);

        _profiles.HoldSaves();
        var earlier = _app.ProfileManager.SaveProfile();
        RemoveTheMod();
        var closing = _app.Shutdown();
        Assert.False(closing.IsCompleted, "Closing did not wait for the saves.");
        _profiles.ReleaseSaves();
        await Task.WhenAll(earlier, closing);

        Assert.Empty(await EnabledAsync(_shown));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveThatHangsDoesNotTrapTheUser(bool withSomethingCaptured)
    {
        await StartAsync();
        _app.SaveLimitOnClose = TimeSpan.FromMilliseconds(50);
        if (withSomethingCaptured)
        {
            await _rig.Decisions.RememberAsync(CycleRig.GameId, "added.log", FileDisposition.Capture);
            Assert.True((await _app.Vfs.MountAsync()).IsSuccess);
            CycleRig.Write(Path.Combine(_rig.Data, "added.log"), "added by the game");
        }

        _profiles.HoldSaves();
        var held = _app.ProfileManager.SaveProfile();

        Assert.True(await _app.Shutdown().WaitAsync(TimeSpan.FromMinutes(1)));

        Assert.False(File.Exists(Path.Combine(_rig.Data, "added.log")));
        Assert.Contains("without waiting", File.ReadAllText(Path.Combine(_root, "cmm.log")));
        _profiles.ReleaseSaves();
        await held;
    }

    [AvaloniaFact]
    public async Task ClosingSavesAnInstallThatEndsWhileItWaitsForIt()
    {
        await StartAsync();
        var files = new PhysicalFileService();
        var management = new GatedModManagementService(
            new ModManagementService(files, _rig.Log, new LibArchiveExtractor()));
        _profiles = new GatedProfileService(_rig.Profiles);
        _app = await App.StartAsync(_rig, profiles: _profiles, management: management);
        var source = Path.Combine(_root, "sources", "Smoke");
        CycleRig.Write(Path.Combine(source, "smoke.esp"), "smoke");

        var installing = _app.Installer.InstallModAtMountPointAsync(source, null);
        await management.Reached;
        await _app.ProfileManager.FinishSavesAsync();
        var closing = _app.Shutdown();
        _profiles.HoldSaves();
        management.Release();
        await installing;
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.False(closing.IsCompleted, "Closing did not wait for the save of the install.");
        _profiles.ReleaseSaves();
        await closing;

        Assert.Contains("Smoke", await EnabledAsync(_shown));
    }

    private async Task StartAsync()
    {
        _rig = new CycleRig(_root);
        await _rig.CreateGameAsync();
        var folder = Path.Combine(_rig.Mods, "Water");
        CycleRig.Write(Path.Combine(folder, "water.esp"), "water");
        _shown = Assert.Single(await _rig.Profiles.ListProfilesAsync(CycleRig.GameId)).Id;
        await _rig.Profiles.SaveProfileAsync(new Profile
        {
            Id = _shown, Name = CycleRig.Profile, GameId = CycleRig.GameId,
            Mods = [new Mod("Water", folder, 0)],
        });
        var fire = Path.Combine(_rig.Mods, "Fire");
        CycleRig.Write(Path.Combine(fire, "fire.esp"), "fire");
        _other = await _rig.Profiles.SaveProfileAsync(new Profile
        {
            Name = "Other", GameId = CycleRig.GameId, Mods = [new Mod("Fire", fire, 0)],
        });

        _profiles = new GatedProfileService(_rig.Profiles);
        _app = await App.StartAsync(_rig, profiles: _profiles);
        Assert.Equal(_shown, _app.ProfileManager.CurrentProfile?.Id);
    }

    private void RemoveTheMod()
    {
        _app.Library.AllMods.Remove(Assert.Single(_app.Library.AllMods, m => m.Name == "Water"));
        _app.ProfileManager.AutoSave();
    }

    private Task NextLoad()
    {
        var done = new TaskCompletionSource();
        var apply = _app.ProfileManager.ProfileLoaded!;
        _app.ProfileManager.ProfileLoaded = async profile =>
        {
            await apply(profile);
            done.TrySetResult();
        };
        return done.Task;
    }

    private async Task<string[]> EnabledAsync(long profile) =>
        (await _rig.Profiles.LoadProfileAsync(profile))!.Mods.Where(m => m.IsEnabled).Select(m => m.Name).ToArray();

    private async Task AssertEachKeptItsOwnAsync()
    {
        Assert.Equal(["Water"], await EnabledAsync(_shown));
        Assert.Equal(["Fire"], await EnabledAsync(_other));
    }
}
