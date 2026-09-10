using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

public interface IVfsOrchestrationService
{
    bool IsMounted { get; }

    /// <summary>
    /// What the last unmount left in the game folder that nobody has ruled on, per mount point.
    /// Whatever had an answer was already carried out and is not here.
    ///
    /// Empty in a settled setup, which is the state the whole feature exists to reach.
    /// </summary>
    IReadOnlyList<MountAftermath> PendingReview { get; }

    /// <summary>
    /// Applies the memory to <see cref="PendingReview"/> again, for after the user has answered.
    /// What still has no answer stays pending.
    /// </summary>
    Task ApplyPendingAsync();
    Task<OperationResult> MountAsync(MountOptions options);
    Task<OperationResult> UnmountAsync();
    void RecoverStaleMounts();
    Task ShutdownCleanupAsync();
}
