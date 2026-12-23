using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Tests.Ui.ViewModels;

internal static class MountToggle
{
    /// <summary>What pressing the Mount / Unmount button comes down to.</summary>
    public static Task<OperationResult> ToggleMountInternal(this VfsLifecycleCoordinator coordinator) =>
        coordinator.IsVfsMounted ? coordinator.UnmountAsync() : coordinator.MountAsync();
}
