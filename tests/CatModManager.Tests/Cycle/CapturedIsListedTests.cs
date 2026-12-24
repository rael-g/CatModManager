using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// What an unmount captures has to be in the list of its profile when the application is next
/// opened, however the mount was taken down. Closing is the way that has no review.
/// </summary>
[Integration]
public sealed class CapturedIsListedTests : IDisposable
{
    private const string Added = "added.log";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Closing_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    /// <summary>Every way the application takes a mount down.</summary>
    public enum TakenDownBy { Closing, TheUser, ALaunchEnding, MountingAnotherProfile }

    [AvaloniaTheory]
    [InlineData(TakenDownBy.Closing)]
    [InlineData(TakenDownBy.TheUser)]
    [InlineData(TakenDownBy.ALaunchEnding)]
    [InlineData(TakenDownBy.MountingAnotherProfile)]
    public async Task WhatWasCapturedIsListedAndDeployedAtTheNextStart(TakenDownBy way)
    {
        var rig = await AGameAsync();
        var other = await rig.Profiles.SaveProfileAsync(new Profile { Name = "Other", GameId = CycleRig.GameId });
        var app = await App.StartAsync(rig);

        MountHold hold = default!;
        if (way == TakenDownBy.ALaunchEnding) hold = await app.Vfs.HoldForLaunchAsync();
        else Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        Assert.True(File.Exists(Path.Combine(rig.Data, "overhaul.esp")), "Nothing was deployed.");
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");

        switch (way)
        {
            case TakenDownBy.Closing:
                await app.Shutdown();
                break;
            case TakenDownBy.TheUser:
                Assert.True((await app.Vfs.UnmountAsync()).IsSuccess);
                break;
            case TakenDownBy.ALaunchEnding:
                Assert.True((await app.Vfs.ReleaseAfterLaunchAsync(hold)).IsSuccess);
                break;
            case TakenDownBy.MountingAnotherProfile:
                Assert.True(await app.ProfileManager.SwitchToAsync(other));
                await app.Vfs.MountAsync();
                break;
        }

        Assert.False(File.Exists(Path.Combine(rig.Data, Added)));
        var reopened = await App.StartAsync(new CycleRig(_root));
        var mounted = reopened.ProfileManager.AvailableProfiles.Single(p => p.Name == CycleRig.Profile);
        Assert.True(await reopened.ProfileManager.SwitchToAsync(mounted.Id));
        var folder = Assert.Single(reopened.Library.AllMods, m => m.ModRootPath == rig.Capture);
        Assert.True(folder.IsEnabled);

        Assert.True((await reopened.Vfs.MountAsync()).IsSuccess);
        Assert.Equal("added by the game", File.ReadAllText(Path.Combine(rig.Data, Added)));
    }

    [AvaloniaFact]
    public async Task FailingToListWhatClosingCapturedIsLoggedAndDoesNotStopTheClose()
    {
        var rig = await AGameAsync();
        var app = await App.StartAsync(rig);
        app.Vfs.ModsChangedOnDisk = _ => throw new IOException("the list cannot be written");
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");

        await app.Vfs.CloseOutAsync("Cycle Game");

        Assert.False(app.Vfs.IsVfsMounted);
        Assert.Contains("the list cannot be written", File.ReadAllText(Path.Combine(_root, "cmm.log")));
    }

    /// <summary>A game with a mod on in its profile, and a decision to capture what will be added.</summary>
    private async Task<CycleRig> AGameAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        var mod = Path.Combine(rig.Mods, CycleRig.FolderModName);
        CycleRig.Write(Path.Combine(mod, "overhaul.esp"), "overhaul");
        var profile = Assert.Single(await rig.Profiles.ListProfilesAsync(CycleRig.GameId));
        await rig.Profiles.SaveProfileAsync(new Profile
        {
            Id = profile.Id,
            Name = profile.Name,
            GameId = CycleRig.GameId,
            Mods = [new Mod(CycleRig.FolderModName, mod, 0) { IsEnabled = true }],
        });
        await rig.Decisions.RememberAsync(CycleRig.GameId, Added, FileDisposition.Capture);
        return rig;
    }
}
