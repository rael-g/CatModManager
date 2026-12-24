using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// The application's mount coordinator over a rig, with a given game and profile on screen. Every
/// question of the review is answered with <see cref="Answer"/>, for the game the question names.
/// </summary>
internal sealed class ScreenOf
{
    public VfsLifecycleCoordinator Coordinator { get; }
    public FileDisposition Answer { get; init; } = FileDisposition.Capture;
    public List<OverwriteReviewRequest> Asked { get; } = [];
    public List<string> Refreshed { get; } = [];

    public ScreenOf(CycleRig rig, long gameId, string profile, ModLibrary? library = null)
    {
        var supports = new GameSupportService(new Support.TempPathService(rig.AppData), rig.Log);
        var config = new GameConfigViewModel(supports, new GameDiscoveryService(supports, []), rig.Log)
        {
            BaseFolderPath = rig.GamePath,
            ModsFolderPath = rig.Mods,
        };
        config.UserMountPoints.Add(new MountPointDef { Id = CycleRig.MountPointId, Name = "Data", Path = "Data" });
        var mods = library ?? new ModLibrary();

        Coordinator = new VfsLifecycleCoordinator(
            rig.Vfs, rig.Log, () => config, () => mods, () => { }, rig.Decisions,
            () => gameId, () => rig.Mods, () => profile)
        {
            ReviewAppearedFiles = async request =>
            {
                Asked.Add(request);
                foreach (var file in request.Appeared)
                    await request.Memory.RememberAsync(request.GameId, file.RelPath, Answer);
            },
            ModsChangedOnDisk = folders =>
            {
                Refreshed.AddRange(folders);
                return Task.CompletedTask;
            },
        };
    }
}
