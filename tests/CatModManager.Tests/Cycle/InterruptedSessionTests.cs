using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// While anything CMM deployed is still in the game folder, a later start finds the mount standing
/// and finishes it by the rules of an ordinary unmount.
/// </summary>
[Integration]
public sealed class InterruptedSessionTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Interrupted_" + Guid.NewGuid().ToString("N"));

    private static readonly MountOwner Owner = new(CycleRig.GameId, CycleRig.Profile);
    private static readonly string Covered = Path.Combine("locked", "covered.dds");
    private static readonly string Rewritten = Path.Combine("config", "rewritten.ini");
    private static readonly string Saved = Path.Combine("Saves", "first.sav");
    private const string Added = "added.log";

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnmountThatFailsHalfwayIsFinishedAfterARestart(bool failingOneWasARecovery)
    {
        var rig = await AGameAsync();
        var before = rig.Snapshot();
        await rig.MountAsync(winner: CycleRig.FolderModName);
        Play(rig);

        var failing = failingOneWasARecovery ? Restarted() : rig;
        using (new Stuck(Path.Combine(rig.Data, Covered)))
            Assert.False((await failing.Vfs.UnmountAsync()).IsSuccess);

        await FinishAfterARestartAsync(before);
    }

    [Fact]
    public async Task AFailedMountThatCouldNotBeRolledBackIsFinishedAfterARestart()
    {
        var rig = await AGameAsync();
        var before = rig.Snapshot();
        Stuck? stuck = null;
        var failing = new CycleRig(_root, store => new FailsAfterDeploying(
            store, BackupFolder.RootFor(rig.GamePath, CycleRig.MountPointId), Covered,
            deployed => stuck = new Stuck(deployed)));

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.MountAsync(winner: CycleRig.FolderModName));
        }
        finally { stuck?.Dispose(); }
        Assert.NotNull(stuck);
        Play(rig);

        await FinishAfterARestartAsync(before);
    }

    [AvaloniaFact]
    public async Task AFailedMountThatIsStillStandingCanBeUnmountedWithoutARestart()
    {
        var rig = await AGameAsync();
        var before = rig.Snapshot();
        Stuck? stuck = null;
        var failing = new CycleRig(_root, store => new FailsAfterDeploying(
            store, BackupFolder.RootFor(rig.GamePath, CycleRig.MountPointId), Covered,
            deployed => stuck = new Stuck(deployed)));
        var library = new ModLibrary();
        library.AllMods.Add(new Mod(
            CycleRig.FolderModName, Path.Combine(rig.Mods, CycleRig.FolderModName), 0)
            { IsEnabled = true });
        var screen = new ScreenOf(failing, CycleRig.GameId, CycleRig.Profile, library);

        try { Assert.False((await screen.Coordinator.MountAsync()).IsSuccess); }
        finally { stuck?.Dispose(); }

        Assert.True(failing.Vfs.IsMounted);
        Assert.Equal([Owner], failing.Vfs.MountedOwners);
        Assert.True(screen.Coordinator.IsVfsMounted);

        var result = await screen.Coordinator.UnmountAsync();

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.False(failing.Vfs.IsMounted);
        Assert.False(screen.Coordinator.IsVfsMounted);
        Assert.Equal(before.Where(IsAFile), rig.Snapshot().Where(IsAFile));
    }

    [Fact]
    public async Task AFailedMountThatWasRolledBackLeavesNothingStanding()
    {
        var rig = await AGameAsync();
        var before = rig.Snapshot();
        var failing = new CycleRig(_root, store => new FailsAfterDeploying(
            store, BackupFolder.RootFor(rig.GamePath, CycleRig.MountPointId), Covered, _ => { }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.MountAsync(winner: CycleRig.FolderModName));

        Assert.Equal(before.Where(IsAFile), rig.Snapshot().Where(IsAFile));
        Assert.False(failing.Vfs.IsMounted);
        Assert.Empty(new CycleRig(_root).Vfs.AdoptExistingMounts());
    }

    [Fact]
    public async Task AMountPointThatCameDownIsStillReviewedWhenAnotherNeededASecondTry()
    {
        var rig = await AGameAsync();
        var extra = Path.Combine(rig.GamePath, "Extra");
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.ArchiveModName, "locked", "extra.esp"), "extra");
        var mounted = await rig.Vfs.MountAsync(new MountOptions
        {
            GameFolderPath = rig.GamePath,
            ActiveMods =
            [
                new Mod("data", Path.Combine(rig.Mods, CycleRig.FolderModName), 0)
                    { IsEnabled = true, MountPointId = CycleRig.MountPointId },
                new Mod("extra", Path.Combine(rig.Mods, CycleRig.ArchiveModName), 1)
                    { IsEnabled = true, MountPointId = "extra" },
            ],
            MountPoints =
            [
                new MountPointDef { Id = CycleRig.MountPointId, Name = "Data", Path = "Data" },
                new MountPointDef { Id = "extra", Name = "Extra", Path = "Extra" },
            ],
            WorkingFolders = [rig.Mods],
            GameId = CycleRig.GameId,
            OverwriteFolderPath = rig.Mods,
            ProfileName = CycleRig.Profile,
        });
        Assert.True(mounted.IsSuccess, mounted.ErrorMessage);
        CycleRig.Write(Path.Combine(rig.Data, Added), "added");
        CycleRig.Write(Path.Combine(extra, Added), "added");

        var second = Restarted();
        using (new Stuck(Path.Combine(extra, "locked", "extra.esp")))
            Assert.False((await second.Vfs.UnmountAsync()).IsSuccess);
        var result = await second.Vfs.UnmountAsync();

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(
            [rig.Data, extra],
            second.Vfs.PendingReview.Select(m => m.MountPoint).Order(StringComparer.Ordinal));
    }

    private static bool IsAFile(KeyValuePair<string, string> entry) => entry.Value != "folder";

    private async Task<CycleRig> AGameAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        CycleRig.Write(Path.Combine(rig.Data, Covered), "shipped");
        CycleRig.Write(Path.Combine(rig.Data, Rewritten), "shipped");

        var mod = Path.Combine(rig.Mods, CycleRig.FolderModName);
        CycleRig.Write(Path.Combine(mod, "overhaul.esp"), "overhaul");
        CycleRig.Write(Path.Combine(mod, CycleRig.Disputed), "modded water");
        CycleRig.Write(Path.Combine(mod, Covered), "modded");

        await rig.Decisions.RememberAsync(CycleRig.GameId, "Saves", FileDisposition.Capture);
        return rig;
    }

    private static void Play(CycleRig rig)
    {
        File.WriteAllText(Path.Combine(rig.Data, Rewritten), "rewritten by the game");
        CycleRig.Write(Path.Combine(rig.Data, Saved), "a save");
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");
    }

    private CycleRig Restarted()
    {
        var rig = new CycleRig(_root);
        Assert.NotEmpty(rig.Vfs.AdoptExistingMounts());
        return rig;
    }

    private async Task FinishAfterARestartAsync(SortedDictionary<string, string> before)
    {
        var rig = Restarted();
        Assert.Equal([Owner], rig.Vfs.MountedOwners);

        var result = await rig.Vfs.UnmountAsync();

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal([Added], rig.Vfs.PendingReview.SelectMany(m => m.Appeared).Select(f => f.RelPath));
        Assert.Equal("a save", File.ReadAllText(Path.Combine(rig.Capture, Saved)));
        Assert.Equal("rewritten by the game", File.ReadAllText(Path.Combine(rig.Data, Rewritten)));

        var untouched = before.Where(e => e.Key != "Data/config/rewritten.ini").ToList();
        Assert.Equal(untouched, rig.Snapshot().Where(e => e.Key != "Data/config/rewritten.ini" && e.Key != "Data/" + Added));
        Assert.False(new CycleRig(_root).Vfs.AdoptExistingMounts().Any());
    }

    internal sealed class FailsAfterDeploying(
        IHardlinkStateStore store, string backupRoot, string at, Action<string> then)
        : HardlinkDriver(store, null, backupRoot)
    {
        internal override void DeployFile(string sourcePath, string destPath, string relPath)
        {
            base.DeployFile(sourcePath, destPath, relPath);
            if (relPath != at) return;

            then(destPath);
            throw new IOException("The mount fails here.");
        }
    }
}
