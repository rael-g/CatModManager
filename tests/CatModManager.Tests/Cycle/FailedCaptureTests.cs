using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using Avalonia.Headless.XUnit;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Cycle;

[Integration]
public sealed class FailedCaptureTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_FailedCapture_" + Guid.NewGuid().ToString("N"));

    private const string Added = "added.ini";

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task ARuleThatCannotBeCarriedOutLeavesTheFileUpForReview()
    {
        var rig = await ASessionThatAddedAFileAsync();
        await rig.Decisions.RememberAsync(CycleRig.GameId, Added, FileDisposition.Capture);

        await rig.Vfs.UnmountAsync();

        AssertLeftForReview(rig);
    }

    [AvaloniaFact]
    public async Task AnAnswerThatCannotBeCarriedOutLeavesTheFileUpForReview()
    {
        var rig = await ASessionThatAddedAFileAsync();
        await rig.Vfs.UnmountAsync();
        Assert.Equal(0, rig.Vfs.NotCaptured);
        await rig.Decisions.RememberAsync(CycleRig.GameId, Added, FileDisposition.Capture);

        var captured = await rig.Vfs.ApplyPendingAsync(CycleRig.GameId);

        Assert.Equal(0, captured);
        AssertLeftForReview(rig);
        Assert.Empty(await rig.Overwrites.LoadAsync(CycleRig.GameId));
    }

    [AvaloniaFact]
    public async Task ACopyThatCannotLeaveTheGameStillPutsTheCaptureFolderOnRecord()
    {
        var rig = await ASessionThatAddedAFileAsync(
            new FileMover(new CrossDeviceSteps { SourceCannotBeDeleted = true }), blocked: false);
        await rig.Decisions.RememberAsync(CycleRig.GameId, Added, FileDisposition.Capture);

        await rig.Vfs.UnmountAsync();

        AssertLeftForReview(rig);
        Assert.Contains(rig.Capture, (await rig.Overwrites.LoadAsync(CycleRig.GameId)).Keys);
    }

    private async Task<CycleRig> ASessionThatAddedAFileAsync(FileMover? mover = null, bool blocked = true)
    {
        var rig = new CycleRig(_root, mover: mover);
        await rig.CreateGameAsync();
        await rig.InstallModsAsync();
        await rig.MountAsync(winner: CycleRig.FolderModName);
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");
        if (blocked) Directory.CreateDirectory(Path.Combine(rig.Capture, Added));
        return rig;
    }

    private static void AssertLeftForReview(CycleRig rig)
    {
        Assert.Equal(1, rig.Vfs.NotCaptured);
        Assert.Equal(Added, Assert.Single(rig.Vfs.PendingReview.SelectMany(m => m.Appeared)).RelPath);
        Assert.Equal("added by the game", File.ReadAllText(Path.Combine(rig.Data, Added)));
    }
}
