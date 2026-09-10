using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <param name="Undecided">
/// What nobody has ruled on. Untouched, and the only thing worth putting in front of the user.
/// </param>
public record DispositionOutcome(
    int Captured, int Discarded, int Ignored, IReadOnlyList<AppearedFile> Undecided);

/// <summary>
/// Carries out what the user already decided about files that appeared in the game folder.
///
/// Everything it does is driven by a recorded answer. A path with no answer is left exactly where it
/// is: the cost of leaving a file in the game folder is a folder that stays dirty, and the cost of
/// moving one that turned out to be the game's is an installation that breaks weeks later.
/// </summary>
public interface IDispositionApplier
{
    /// <param name="captureRoot">Where captured files go, keeping their path below the mount point.</param>
    Task<DispositionOutcome> ApplyAsync(
        long gameId, string mountPoint, string captureRoot, IReadOnlyList<AppearedFile> appeared);
}
