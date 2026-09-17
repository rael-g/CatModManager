using System.Collections.Generic;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

public interface IConflictResolver
{
    /// <param name="dataSubFolder">
    /// The relative path inside the game folder where mods land (e.g. "Data" or "LiesofP\Content\Paks\~mods").
    /// Used to auto-strip any matching prefix from mod files regardless of how the mod author packaged them.
    /// </param>
    /// <param name="excludedPaths">
    /// Absolute paths the base folder scan must not descend into: a nested mount point, and the mod
    /// and download folders when they sit inside the game folder.
    /// </param>
    /// <param name="owners">
    /// Filled, when given, with the mod that won each key. Keys the base folder contributed get no
    /// entry, so a key missing here came from the game rather than from a mod.
    /// </param>
    IDictionary<string, IFileSource> ResolveConflicts(
        IEnumerable<Mod> activeMods,
        string? baseFolderPath,
        string? dataSubFolder = null,
        IReadOnlyCollection<string>? excludedPaths = null,
        IDictionary<string, Mod>? owners = null);

    /// <summary>
    /// Returns per-mod conflict metadata: which files each mod wins or loses.
    /// </summary>
    IReadOnlyList<ConflictReport> GetConflictReport(IEnumerable<Mod> activeMods);
}
