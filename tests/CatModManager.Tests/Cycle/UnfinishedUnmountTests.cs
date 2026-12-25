using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>An unmount with a file the system will not let go of.</summary>
[Integration]
public sealed class UnfinishedUnmountTests : IDisposable
{
    private const string Said = "Everything was put back except 1 of ";

    private static readonly string InData = Path.Combine("locked", "data.esp");
    private static readonly string InExtra = Path.Combine("locked", "extra.esp");

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Unfinished_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAdoptedMountPutsBackEverythingElseAndSaysWhatIsLeft(bool stuckInExtra)
    {
        var (_, deployed) = await MountedAsync();
        var rig = new CycleRig(_root);
        var screen = new ScreenOf(rig, CycleRig.GameId, CycleRig.Profile);
        var told = string.Empty;
        screen.Coordinator.Tell = (_, detail) => { told = detail; return Task.CompletedTask; };
        screen.Coordinator.AdoptWhatIsAlreadyMounted();
        var stuck = stuckInExtra ? deployed.Extra : deployed.Data;
        var free = stuckInExtra ? deployed.Data : deployed.Extra;

        using (new Stuck(stuck))
            Assert.False((await screen.Coordinator.UnmountAsync()).IsSuccess);

        Assert.StartsWith(Said, told);
        Assert.Contains(stuckInExtra ? InExtra : InData, told);
        Assert.False(File.Exists(free), "What was not stuck is still deployed.");
        Assert.True((await screen.Coordinator.UnmountAsync()).IsSuccess);
        Assert.False(File.Exists(stuck));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryMountPointWithStuckFilesIsNamed(bool adopted)
    {
        var (mountedBy, deployed) = await MountedAsync();
        var rig = adopted ? new CycleRig(_root) : mountedBy;
        if (adopted) rig.Vfs.AdoptExistingMounts();

        using (new Stuck(deployed.Data))
        using (new Stuck(deployed.Extra))
        {
            var result = await rig.Vfs.UnmountAsync();

            Assert.False(result.IsSuccess);
            Assert.Contains(InData, result.ErrorMessage);
            Assert.Contains(InExtra, result.ErrorMessage);
            Assert.DoesNotContain('\u2014', result.ErrorMessage!);
        }

        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);
        Assert.False(File.Exists(deployed.Data) || File.Exists(deployed.Extra));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingSaysWhatIsLeftAndTheUserDecides(bool closeAnyway)
    {
        var (rig, deployed) = await MountedAsync();
        var screen = new ScreenOf(rig, CycleRig.GameId, CycleRig.Profile);
        var told = string.Empty;
        screen.Coordinator.ConfirmUnmountOnClose = _ => Task.FromResult(true);
        screen.Coordinator.ConfirmCloseAfterFailedUnmount = detail =>
        {
            told = detail;
            return Task.FromResult(closeAnyway);
        };

        using (new Stuck(deployed.Data))
            Assert.Equal(closeAnyway, await screen.Coordinator.CloseOutAsync("Cycle Game"));

        Assert.StartsWith(Said, told);
        Assert.True(screen.Coordinator.IsVfsMounted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadsStopOnlyWhenTheWindowIsGoing(bool closeAnyway)
    {
        var (_, deployed) = await MountedAsync();
        var stopped = false;
        var session = new AppSessionState();
        var app = await App.StartAsync(new CycleRig(_root), session);
        session.StopDownloads = () => { stopped = true; return Task.CompletedTask; };
        app.Vfs.ConfirmCloseAfterFailedUnmount = _ => Task.FromResult(closeAnyway);

        using (new Stuck(deployed.Data))
            Assert.Equal(closeAnyway, await app.Shutdown());

        Assert.Equal(closeAnyway, stopped);
    }

    /// <summary>Two mount points up, each with one file in a folder of its own.</summary>
    private async Task<(CycleRig Rig, (string Data, string Extra) Deployed)> MountedAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.FolderModName, InData), "data");
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.ArchiveModName, InExtra), "extra");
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
            GameId = CycleRig.GameId,
            ProfileName = CycleRig.Profile,
        });
        Assert.True(mounted.IsSuccess, mounted.ErrorMessage);

        var deployed = (Path.Combine(rig.Data, InData), Path.Combine(rig.GamePath, "Extra", InExtra));
        Assert.True(File.Exists(deployed.Item1) && File.Exists(deployed.Item2), "Nothing was deployed.");
        return (rig, deployed);
    }
}
