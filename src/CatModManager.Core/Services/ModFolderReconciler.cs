using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>
/// Works out what changed between the mod list a profile remembers and what is actually on disk.
///
/// The profile is the source of truth for everything the user decided — order, enabled state,
/// category, mount point — and the folder is the source of truth for what exists. So a mod present
/// in both is kept untouched: re-reading it from disk would silently throw away those decisions.
/// Only the difference is applied.
/// </summary>
public static class ModFolderReconciler
{
    /// <param name="existing">The current list, highest priority first.</param>
    /// <param name="scanned">What the scanner found, in whatever order it found it.</param>
    /// <param name="overwrites">
    /// Capture folders by path, mapped to the mount point they capture out of. A scan reads names
    /// and paths off the disk and has no way to tell one of these folders from a mod the user
    /// installed; this is what tells it apart.
    /// </param>
    /// <param name="adopt">
    /// Capture folders this scan may take into the list, by path. Any other one it finds is left
    /// where it is: a capture folder belongs to the profile that filled it, the library is shared
    /// between profiles, and a scan that took them all would show every profile's captures in
    /// whichever profile happens to be open. Only a mount that just captured has one to adopt.
    /// </param>
    public static ModReconcileResult Reconcile(
        IReadOnlyList<Mod> existing,
        IReadOnlyList<Mod> scanned,
        IReadOnlyDictionary<string, string>? overwrites = null,
        IReadOnlyCollection<string>? adopt = null)
    {
        var onDisk = new HashSet<string>(scanned.Select(m => PathKey(m.ModRootPath)), StringComparer.Ordinal);
        var known  = new HashSet<string>(existing.Select(m => PathKey(m.ModRootPath)), StringComparer.Ordinal);

        if (overwrites is { Count: > 0 })
            foreach (var mod in existing.Concat(scanned))
                if (overwrites.TryGetValue(PathKey(mod.ModRootPath), out var mountPointId))
                {
                    mod.IsOverwrite   = true;
                    mod.IsPinned      = true;
                    mod.MountPointId ??= mountPointId;
                }

        var adoptable = new HashSet<string>(
            (adopt ?? []).Select(PathKey), StringComparer.Ordinal);

        var removed = existing.Where(m => !m.IsInstalling && !onDisk.Contains(PathKey(m.ModRootPath))).ToList();

        // A capture folder that is not this profile's leaves the list even though it is on disk.
        // Keeping it deploys another profile's captured files over the game — asked for nothing and
        // winning over every mod, because a capture folder outranks them all.
        if (adopt != null)
            removed.AddRange(existing.Where(m => m.IsOverwrite)
                                     .Where(m => !adoptable.Contains(PathKey(m.ModRootPath)))
                                     .Where(m => !removed.Contains(m)));

        var added = scanned.Where(m => !known.Contains(PathKey(m.ModRootPath)))
                           .Where(m => !m.IsOverwrite || adoptable.Contains(PathKey(m.ModRootPath)))
                           .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                           .ToList();

        foreach (var mod in added)
            mod.IsEnabled = mod.IsOverwrite;

        var removedSet = new HashSet<Mod>(removed);

        var kept = added.Concat(existing.Where(m => !removedSet.Contains(m))).ToList();

        return new ModReconcileResult(kept, added, removed);
    }

    /// <summary>
    /// Paths compared as text, case-sensitively. This runs on Linux, where two paths differing only
    /// in case are two different folders — folding them would merge unrelated mods into one.
    /// </summary>
    public static string PathKey(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch { return path; }
    }
}

/// <param name="Mods">The reconciled list, highest priority first. Priorities are not renumbered.</param>
/// <param name="Added">Newly discovered mods, already appended to <paramref name="Mods"/>.</param>
/// <param name="Removed">Mods whose folder is gone, already absent from <paramref name="Mods"/>.</param>
public readonly record struct ModReconcileResult(
    IReadOnlyList<Mod> Mods,
    IReadOnlyList<Mod> Added,
    IReadOnlyList<Mod> Removed);
