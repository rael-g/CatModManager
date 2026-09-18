using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.Core.Services;

/// <summary>
/// Which folders in the mods library CMM captures into, which mount point each one belongs to, and
/// whose it is.
///
/// The folder is a mod in every mechanism, so it needs a <c>MountPointId</c> like any other — and
/// that is data, not something to be read back out of the display name. Whoever captures into the
/// folder knows the mount point and records it here; whoever scans the library asks.
/// </summary>
public interface IOverwriteRegistry
{
    /// <summary>
    /// Every capture folder of a game, by full folder path, mapped to its mount point id — whichever
    /// profile it belongs to. This is what tells a scan that a folder is one of these at all, and
    /// that is true of another profile's as much as of the open one's.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> LoadAsync(long gameId);

    /// <summary>The capture folders of a game that belong to one profile.</summary>
    Task<IReadOnlyCollection<string>> OwnedByAsync(long gameId, long profileId);

    /// <summary>
    /// The capture folders of a game that belong to nobody — rows written before an owner was
    /// recorded. Whoever can show they are not someone else's may claim them.
    /// </summary>
    Task<IReadOnlyCollection<string>> UnownedAsync(long gameId);

    /// <summary>
    /// Records a folder as a capture folder of one profile. Repeating it updates the mount point,
    /// and claims a folder that had no owner.
    /// </summary>
    Task RegisterAsync(long gameId, long profileId, string folderPath, string mountPointId);
}
