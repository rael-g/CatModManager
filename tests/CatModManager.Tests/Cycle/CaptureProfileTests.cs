using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// What a session left belongs to the profile that was mounted, whichever one is selected when the
/// user gets to answer for it.
/// </summary>
[Integration]
public sealed class CaptureProfileTests : IDisposable
{
    private const string Added = "added.log";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Profile_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnswerCapturesIntoTheMountedProfileNotTheSelectedOne(bool crashed)
    {
        var (rig, selected) = await ASessionEndedWithAnotherProfileSelectedAsync(crashed, forgetting: false);

        await AnswerCaptureAsync(rig, selected);

        Assert.True(File.Exists(Path.Combine(rig.Capture, Added)), "Not in the mounted profile's folder.");
        Assert.False(File.Exists(Path.Combine(selected, Added)));
    }

    [Fact]
    public async Task TheSelectedProfileServesAMountThatRecordedNoCaptureFolder()
    {
        var (rig, selected) = await ASessionEndedWithAnotherProfileSelectedAsync(crashed: true, forgetting: true);

        await AnswerCaptureAsync(rig, selected);

        Assert.True(File.Exists(Path.Combine(selected, Added)));
    }

    private async Task<(CycleRig Rig, string Selected)> ASessionEndedWithAnotherProfileSelectedAsync(
        bool crashed, bool forgetting)
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.FolderModName, "overhaul.esp"), "overhaul");
        await rig.MountAsync(winner: CycleRig.FolderModName);
        if (forgetting) rig.ForgetWhereCapturesGo();
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");

        var ending = crashed ? new CycleRig(_root) : rig;
        if (crashed) Assert.NotEmpty(ending.Vfs.AdoptExistingMounts());
        Assert.True((await ending.Vfs.UnmountAsync()).IsSuccess);

        return (ending, OverwriteFolder.PathFor(rig.Mods, "Other", CycleRig.MountPointId));
    }

    private static async Task AnswerCaptureAsync(CycleRig rig, string selected)
    {
        await rig.Decisions.RememberAsync(CycleRig.GameId, Added, FileDisposition.Capture);

        var captured = await rig.Vfs.ApplyPendingAsync(CycleRig.GameId, new Dictionary<string, CaptureTarget>
        {
            [rig.Data] = new(selected, CycleRig.MountPointId),
        });

        Assert.Equal(1, captured);
    }
}
