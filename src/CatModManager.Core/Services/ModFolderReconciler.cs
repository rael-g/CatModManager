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
    public static ModReconcileResult Reconcile(IReadOnlyList<Mod> existing, IReadOnlyList<Mod> scanned)
    {
        var onDisk = new HashSet<string>(scanned.Select(m => Key(m.ModRootPath)), StringComparer.Ordinal);
        var known  = new HashSet<string>(existing.Select(m => Key(m.ModRootPath)), StringComparer.Ordinal);

        // A mod still being unpacked has no folder yet — dropping it would delete a row from under an
        // install in progress and orphan its cancel button.
        var removed = existing.Where(m => !m.IsInstalling && !onDisk.Contains(Key(m.ModRootPath))).ToList();

        // The overwrite folder leads, because it holds what every other mod deposited and then some:
        // deployed under one of them, a file the user chose to keep would be overwritten by the mod
        // it was captured from.
        var added = scanned.Where(m => !known.Contains(Key(m.ModRootPath)))
                           .OrderByDescending(m => m.IsOverwrite)
                           .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                           .ToList();

        // Off by default, which is what makes the highest priority safe to hand out: the mod sits
        // where the user can reach it and contributes no file until it is turned on.
        //
        // The overwrite folder is the exception, and it is not really one: its contents are files
        // the user asked to keep in the game folder, and a captured file that does not come back is
        // a file they lost. It also already knows where it deploys.
        foreach (var mod in added)
        {
            mod.IsEnabled = mod.IsOverwrite;
            mod.MountPointId ??= OverwriteFolder.MountPointIdOf(mod.Name);
        }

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
    private static string Key(string path)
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
