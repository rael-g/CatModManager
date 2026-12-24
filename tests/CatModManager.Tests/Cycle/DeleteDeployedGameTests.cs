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

/// <summary>A game with anything of it deployed cannot be deleted, whichever profile is open.</summary>
[Integration]
public sealed class DeleteDeployedGameTests : IDisposable
{
    private static readonly string Covered = Path.Combine("locked", "covered.dds");

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Delete_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task NotWhileTheOpenProfileIsMounted()
    {
        var (rig, _) = await AGameAsync();
        var app = await App.StartAsync(rig);
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);

        await AssertRefusedAsync(rig, app);
    }

    [AvaloniaFact]
    public async Task NotWhileAnotherOfItsProfilesIsMounted()
    {
        var (rig, other) = await AGameAsync();
        var app = await App.StartAsync(rig);
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        Assert.True(await app.ProfileManager.SwitchToAsync(other));

        await AssertRefusedAsync(rig, app);
    }

    [AvaloniaFact]
    public async Task NotWhileAMountFromAnEarlierSessionStands()
    {
        var (rig, other) = await AGameAsync();
        var earlier = await App.StartAsync(rig);
        Assert.True((await earlier.Vfs.MountAsync()).IsSuccess);
        var app = await App.StartAsync(new CycleRig(_root));
        Assert.True(await app.ProfileManager.SwitchToAsync(other));

        await AssertRefusedAsync(rig, app);
    }

    [AvaloniaFact]
    public async Task NotWhileAFailedMountIsStillStanding()
    {
        var (rig, other) = await AGameAsync();
        Stuck? stuck = null;
        var failing = new CycleRig(_root, store => new InterruptedSessionTests.FailsAfterDeploying(
            store, BackupFolder.RootFor(rig.GamePath, CycleRig.MountPointId), Covered,
            deployed => stuck = new Stuck(deployed)));
        var app = await App.StartAsync(failing);

        try { Assert.False((await app.Vfs.MountAsync()).IsSuccess); }
        finally { stuck?.Dispose(); }
        Assert.True(File.Exists(Path.Combine(rig.Data, Covered)), "Nothing was left deployed.");
        Assert.True(await app.ProfileManager.SwitchToAsync(other));

        await AssertRefusedAsync(rig, app);
    }

    [AvaloniaFact]
    public async Task NotWhenItWasMountedWhileTheDeletionWasBeingConfirmed()
    {
        var (rig, _) = await AGameAsync();
        var app = await App.StartAsync(rig);
        app.GameManager.ConfirmDelete = async (_, _) =>
        {
            Assert.True((await app.Vfs.MountAsync()).IsSuccess);
            return GameDeleteChoice.RecordOnly;
        };

        await AssertRefusedAsync(rig, app);
    }

    [AvaloniaFact]
    public async Task AMountOfAnotherGameDoesNotStandInTheWay()
    {
        var (rig, _) = await AGameAsync();
        var otherGame = await rig.CreateOtherGameAsync();
        var app = await App.StartAsync(rig);
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        Assert.True(await app.GameManager.SwitchToAsync(otherGame));

        await app.GameManager.DeleteGame();

        Assert.Equal([CycleRig.GameId], (await rig.Games.ListGamesAsync()).Select(g => g.Id));
    }

    private static async Task AssertRefusedAsync(CycleRig rig, MainWindowViewModel app)
    {
        await app.GameManager.DeleteGame();

        Assert.Contains(await rig.Games.ListGamesAsync(), g => g.Id == CycleRig.GameId);
    }

    /// <summary>A game with a mod on in its default profile, and a second profile with nothing.</summary>
    private async Task<(CycleRig Rig, long OtherProfile)> AGameAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        var mod = Path.Combine(rig.Mods, CycleRig.FolderModName);
        CycleRig.Write(Path.Combine(mod, Covered), "from the mod");
        var profile = Assert.Single(await rig.Profiles.ListProfilesAsync(CycleRig.GameId));
        await rig.Profiles.SaveProfileAsync(new Profile
        {
            Id = profile.Id,
            Name = profile.Name,
            GameId = CycleRig.GameId,
            Mods = [new Mod(CycleRig.FolderModName, mod, 0) { IsEnabled = true }],
        });
        var other = await rig.Profiles.SaveProfileAsync(new Profile { Name = "Other", GameId = CycleRig.GameId });
        return (rig, other);
    }
}
