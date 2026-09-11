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
    public static ModReconcileResult Reconcile(
        IReadOnlyList<Mod> existing,
        IReadOnlyList<Mod> scanned,
        IReadOnlyDictionary<string, string>? overwrites = null)
    {
        var onDisk = new HashSet<string>(scanned.Select(m => PathKey(m.ModRootPath)), StringComparer.Ordinal);
        var known  = new HashSet<string>(existing.Select(m => PathKey(m.ModRootPath)), StringComparer.Ordinal);

        // A mod still being unpacked has no folder yet — dropping it would delete a row from under an
        // install in progress and orphan its cancel button.
        var removed = existing.Where(m => !m.IsInstalling && !onDisk.Contains(PathKey(m.ModRootPath))).ToList();

        // Applied to the whole list, not just to what is new: IsOverwrite is not written to the
        // profile, so every mod comes back from a reload not knowing it is one.
        if (overwrites is { Count: > 0 })
            foreach (var mod in existing.Concat(scanned))
                if (overwrites.TryGetValue(PathKey(mod.ModRootPath), out var mountPointId))
                {
                    mod.IsOverwrite   = true;
                    mod.IsPinned      = true;
                    mod.MountPointId ??= mountPointId;
                }

        var added = scanned.Where(m => !known.Contains(PathKey(m.ModRootPath)))
                           .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                           .ToList();

        // Off by default, which is what makes the highest priority safe to hand out: the mod sits
        // where the user can reach it and contributes no file until it is turned on.
        //
        // A capture folder is the exception, and it is not really one: its contents are files the
        // user asked to keep in the game folder, and a captured file that does not come back is a
        // file they lost. Its place in the pinned band is set above, with the rest of what being a
        // capture folder means — deployed under a mod it captured from, a kept file would be buried
        // by the mod it was kept from, and that has to hold on every load, not only on discovery.
        foreach (var mod in added)
            mod.IsEnabled = mod.IsOverwrite;

        var removedSet = new HashSet<Mod>(removed);

        // Highest priority first, same as a mod installed through the app. A mod that was just
        // found is the one about to be worked on, and the far end of the list is where it is lost.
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
