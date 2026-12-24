using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>What a mount left is ruled by the decisions of its own game, not of the one on screen.</summary>
[Integration]
public sealed class MountsGameTests : IDisposable
{
    private const long OtherGame = 2;
    private const string Added = "added.log";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Game_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task TheQuestionAndItsAnswerAreTheMountsGames()
    {
        var rig = await ASessionThatDiedAsync();
        await rig.Decisions.RememberAsync(OtherGame, Added, FileDisposition.Ignore);
        var screen = new ScreenOf(rig, OtherGame, CycleRig.Profile);

        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);
        await screen.Coordinator.ReviewWhatAppearedAsync();

        Assert.Equal(CycleRig.GameId, Assert.Single(screen.Asked).GameId);
        Assert.Equal(FileDisposition.Capture, (await rig.Decisions.LoadAsync(CycleRig.GameId)).For(Added));
        Assert.True(File.Exists(Path.Combine(rig.Capture, Added)));
    }

    [AvaloniaFact]
    public async Task WithNoGameOnScreenTheMountIsStillAskedAbout()
    {
        var rig = await ASessionThatDiedAsync();
        var screen = new ScreenOf(rig, gameId: 0, CycleRig.Profile);

        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);
        await screen.Coordinator.ReviewWhatAppearedAsync();

        Assert.Equal(CycleRig.GameId, Assert.Single(screen.Asked).GameId);
    }

    [AvaloniaFact]
    public async Task AMountThatNamesNoGameIsRuledByTheOneOnScreen()
    {
        var rig = await ASessionThatDiedAsync(forgettingWhose: true);
        var screen = new ScreenOf(rig, OtherGame, CycleRig.Profile);

        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);
        await screen.Coordinator.ReviewWhatAppearedAsync();

        Assert.Equal(OtherGame, Assert.Single(screen.Asked).GameId);
        Assert.Equal([], rig.Vfs.PendingReview.SelectMany(m => m.Appeared));
    }

    private async Task<CycleRig> ASessionThatDiedAsync(bool forgettingWhose = false)
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        Assert.Equal(OtherGame, await rig.CreateOtherGameAsync());
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.FolderModName, "overhaul.esp"), "overhaul");
        await rig.MountAsync(winner: CycleRig.FolderModName);
        if (forgettingWhose) rig.ForgetWhoseItIs();
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");

        var restarted = new CycleRig(_root);
        Assert.NotEmpty(restarted.Vfs.AdoptExistingMounts());
        return restarted;
    }
}
