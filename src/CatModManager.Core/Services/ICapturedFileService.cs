using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>
/// The two ways out of the capture folder.
///
/// Capturing is a holding answer: the file is out of the game folder and still there, but it is not
/// yet anything. A file that turned out to belong to a tool the user wants to keep configuring
/// should be a mod of its own, and one that turned out to be the game's should go back. Without
/// these the folder only ever grows, and the user's only tool for it is a file manager.
/// </summary>
public interface ICapturedFileService
{
    /// <summary>
    /// Moves an entry out of the capture folder into a mod folder of its own, keeping its path below
    /// the mount point so it deploys exactly where it was captured from.
    /// </summary>
    /// <param name="relPath">The entry, file or folder, relative to the capture folder.</param>
    /// <param name="modName">The new mod's folder name. Fails rather than merging if it is taken.</param>
    /// <returns>The new mod's root path.</returns>
    Task<OperationResult<string>> PromoteAsync(
        string captureFolder, string relPath, string modsFolder, string modName);

    /// <summary>
    /// Puts an entry back in the game folder where it was captured from, and forgets the rule that
    /// captured it — returning a file while the rule stands takes it away again on the next unmount.
    ///
    /// Fails rather than overwriting: anything already sitting at that path is either the game's or
    /// a mount in progress, and neither is this file.
    /// </summary>
    Task<OperationResult> ReturnToOriginAsync(
        long gameId, string captureFolder, string relPath, string mountPointPath);
}
