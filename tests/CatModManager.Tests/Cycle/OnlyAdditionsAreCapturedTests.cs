using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// The review and the recorded decisions are about what a session added. A file that was in the game
/// folder before the mount stays there, whoever changed it and however.
/// </summary>
[Integration]
public sealed class OnlyAdditionsAreCapturedTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Additions_" + Guid.NewGuid().ToString("N"));

    private static readonly string Replaced = Path.Combine("config", "replaced.ini");
    private static readonly string Rewritten = Path.Combine("config", "rewritten.ini");
    private static readonly string Added = Path.Combine("config", "added.ini");

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACaptureRuleOverAFolderTakesWhatWasAddedAndNoOriginal(bool crashed)
    {
        var rig = await AGameAsync();
        await rig.Decisions.RememberAsync(CycleRig.GameId, "config", FileDisposition.Capture);

        await rig.MountAsync(winner: CycleRig.FolderModName);
        Replace(Path.Combine(rig.Data, Replaced), "replaced by an update");
        File.WriteAllText(Path.Combine(rig.Data, Rewritten), "rewritten by the game");
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");
        var ended = await EndAsync(rig, crashed);

        Assert.True(File.Exists(Path.Combine(ended.Data, Replaced)), "The replaced original left the game.");
        Assert.True(File.Exists(Path.Combine(ended.Data, Rewritten)), "The rewritten original left the game.");
        Assert.Equal("replaced by an update", Read(ended.Data, Replaced));
        Assert.Equal("rewritten by the game", Read(ended.Data, Rewritten));
        Assert.Equal("added by the game", Read(ended.Capture, Added));
        Assert.False(File.Exists(Path.Combine(ended.Data, Added)));
        Assert.Equal([], Asked(ended));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutARuleOnlyWhatWasAddedIsAskedAbout(bool crashed)
    {
        var rig = await AGameAsync();

        await rig.MountAsync(winner: CycleRig.FolderModName);
        Replace(Path.Combine(rig.Data, Replaced), "replaced by an update");
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by an update");
        var ended = await EndAsync(rig, crashed);

        Assert.Equal([Added], Asked(ended));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatWasLeftUnansweredIsAskedAboutAfterTheNextSession(bool crashed)
    {
        var rig = await AGameAsync();
        await rig.MountAsync(winner: CycleRig.FolderModName);
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");
        var first = await EndAsync(rig, crashed);
        Assert.Equal([Added], Asked(first));

        await first.MountAsync(winner: CycleRig.FolderModName);
        var second = await EndAsync(first, crashed);

        Assert.Equal([Added], Asked(second));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOriginalOfAnInnerMountPointIsInNeitherReview(bool crashed)
    {
        var rig = await AGameAsync();
        var mounted = await rig.Vfs.MountAsync(new MountOptions
        {
            GameFolderPath = rig.GamePath,
            ActiveMods =
            [
                new Mod("outer", Path.Combine(rig.Mods, CycleRig.FolderModName), 0)
                    { IsEnabled = true, MountPointId = "root" },
                new Mod("inner", Path.Combine(rig.Mods, CycleRig.ArchiveModName), 1)
                    { IsEnabled = true, MountPointId = CycleRig.MountPointId },
            ],
            MountPoints =
            [
                new MountPointDef { Id = "root", Name = "Root", Path = "" },
                new MountPointDef { Id = CycleRig.MountPointId, Name = "Data", Path = "Data" },
            ],
            WorkingFolders = [rig.Mods],
            GameId = CycleRig.GameId,
            OverwriteFolderPath = rig.Mods,
            ProfileName = CycleRig.Profile,
        });
        Assert.True(mounted.IsSuccess, mounted.ErrorMessage);

        Replace(Path.Combine(rig.Data, Replaced), "replaced by an update");
        var ended = await EndAsync(rig, crashed);

        Assert.Equal([], Asked(ended));
        Assert.Equal("replaced by an update", Read(ended.Data, Replaced));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMountWithNoRecordedNamesIsSurveyedAsBefore(bool crashed)
    {
        var rig = await AGameAsync();
        await rig.MountAsync(winner: CycleRig.FolderModName);
        rig.ForgetWhatWasThere();

        Replace(Path.Combine(rig.Data, Replaced), "replaced by an update");
        var ended = await EndAsync(rig, crashed);

        Assert.Equal([Replaced], Asked(ended));
        Assert.Contains("was not recorded", File.ReadAllText(Path.Combine(_root, "cmm.log")));
    }

    private async Task<CycleRig> AGameAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        CycleRig.Write(Path.Combine(rig.Data, Replaced), "shipped");
        CycleRig.Write(Path.Combine(rig.Data, Rewritten), "shipped");
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.FolderModName, "overhaul.esp"), "overhaul");
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.ArchiveModName, "better.esp"), "better");
        return rig;
    }

    /// <summary>Unmounts, either as the session that mounted or as the one that finds it standing.</summary>
    private async Task<CycleRig> EndAsync(CycleRig rig, bool crashed)
    {
        var ending = crashed ? new CycleRig(_root) : rig;
        if (crashed) Assert.NotEmpty(ending.Vfs.AdoptExistingMounts());

        var result = await ending.Vfs.UnmountAsync();
        Assert.True(result.IsSuccess, result.ErrorMessage);
        return ending;
    }

    private static string[] Asked(CycleRig rig) =>
        rig.Vfs.PendingReview.SelectMany(m => m.Appeared).Select(f => f.RelPath).Order().ToArray();

    private static void Replace(string path, string text)
    {
        var temporary = path + ".new";
        File.WriteAllText(temporary, text);
        File.Move(temporary, path, overwrite: true);
    }

    private static string Read(string folder, string relative) => File.ReadAllText(Path.Combine(folder, relative));
}
