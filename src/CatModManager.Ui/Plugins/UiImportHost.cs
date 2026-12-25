using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using CatModManager.Core.Imports;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Plugins;

/// <summary>
/// What an import asks of the running application. The open game and the open profile are held in
/// memory, so a change to them goes through the screen, or the next save from it undoes the change.
/// </summary>
public sealed class UiImportHost(Func<MainWindowViewModel> shell) : IImportHost
{
    public Task EditProfileAsync(long gameId, long profileId, Func<List<Mod>, Mod> edit) =>
        Dispatcher.UIThread.InvokeAsync(() => shell().EditProfileAsync(gameId, profileId, edit));

    public Task AddMountPointsAsync(long gameId, IReadOnlyList<MountPointDef> mountPoints) =>
        Dispatcher.UIThread.InvokeAsync(() => shell().AddMountPointsAsync(gameId, mountPoints));

    public Task RemoveMountPointsAsync(long gameId, IReadOnlyList<string> ids) =>
        Dispatcher.UIThread.InvokeAsync(() => shell().RemoveMountPointsAsync(gameId, ids));

    public Task<PlannedInstall?> PlanAsync(PlanRequest request) =>
        Dispatcher.UIThread.InvokeAsync(() => shell().PlanInstallAsync(request));
}
