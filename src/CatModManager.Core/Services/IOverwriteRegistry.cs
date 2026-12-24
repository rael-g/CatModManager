using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.Core.Services;

/// <summary>
/// Which folders in the mods library CMM captures into, and which mount point each one belongs to.
///
/// The folder is a mod in every mechanism, so it needs a <c>MountPointId</c> like any other — and
/// that is data, not something to be read back out of the display name. Whoever captures into the
/// folder knows the mount point and records it here; whoever scans the library asks.
/// </summary>
public interface IOverwriteRegistry
{
    /// <summary>Every capture folder of a game, by full folder path, mapped to its mount point id.</summary>
    Task<IReadOnlyDictionary<string, string>> LoadAsync(long gameId);

    /// <summary>The profile recorded for each capture folder that has one, across every game.</summary>
    Task<IReadOnlyList<(string Path, long ProfileId)>> OwnersAsync();

    /// <summary>
    /// Records a folder as a capture folder. Repeating it updates the mount point. A profile is
    /// recorded only on a folder that has none: a folder never changes hands.
    /// </summary>
    Task RegisterAsync(long gameId, string folderPath, string mountPointId, long profileId = 0);

    /// <summary>
    /// Drops the record, for a folder that is gone. A row pointing at a deleted folder makes every
    /// scan call it a capture folder again if the name is ever reused.
    /// </summary>
    Task ForgetAsync(long gameId, string folderPath);

    /// <summary>Leaves the record of a folder <paramref name="profileId"/> owned without an owner.</summary>
    Task DisownAsync(long profileId, string folderPath);
}
