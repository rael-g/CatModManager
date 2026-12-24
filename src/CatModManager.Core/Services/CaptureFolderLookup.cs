using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>
/// Which folder a profile captures into at a mount point. A capture folder belongs to one profile:
/// the one whose saved list holds it, or that a mount records it for.
/// </summary>
internal sealed class CaptureFolderLookup(
    IProfileService profiles, IOverwriteRegistry overwrites, IHardlinkStateStore store)
{
    /// <summary>Names that differ only in case are one folder on NTFS and exFAT libraries.</summary>
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    /// <param name="unused">The folder must not be on disk either, because it is about to be written over.</param>
    public async Task<string> FindAsync(string modsFolder, MountOwner owner, string mountPointId, bool unused)
    {
        var captures = await overwrites.LoadAsync(owner.GameId);
        var held     = new List<string>();
        var others   = new HashSet<string>(Names);
        bool found   = false;

        foreach (var summary in await profiles.ListProfilesAsync(owner.GameId))
        {
            var paths = (await profiles.LoadProfileAsync(summary.Id))?.Mods
                .Select(m => ModFolderReconciler.PathKey(m.ModRootPath)) ?? [];

            if (!found && summary.Name == owner.ProfileName)
            {
                found = true;
                held.AddRange(paths);
            }
            else others.UnionWith(paths);
        }

        string? recorded = null;
        var recordedForOthers = new HashSet<string>(Names);

        foreach (var mountPoint in store.StartedMounts())
        {
            if (store.CaptureTargetOf(mountPoint) is not { } target) continue;
            if (store.OwnerOf(mountPoint) is not { } by || by.GameId != owner.GameId) continue;

            if (by != owner) recordedForOthers.Add(ModFolderReconciler.PathKey(target.Root));
            else if (target.MountPointId == mountPointId) recorded = target.Root;
        }

        var legacy   = OverwriteFolder.LegacyPathFor(modsFolder, owner.ProfileName, mountPointId);
        var portable = Path.Combine(modsFolder, OverwriteFolder.NameFor(owner.ProfileName, mountPointId));
        var spelled  = new HashSet<string>(
            [ModFolderReconciler.PathKey(legacy), ModFolderReconciler.PathKey(portable)], Names);

        var library = ModFolderReconciler.PathKey(modsFolder);
        var mine = held
            .Where(p => captures.TryGetValue(p, out var mp) && mp == mountPointId)
            .Where(p => Path.GetDirectoryName(p) == library)
            .ToList();

        // A list can hold another profile's folder, taken in by an earlier version's scan.
        var kept = mine.Where(p => !others.Contains(p)).OrderByDescending(spelled.Contains).FirstOrDefault()
                   ?? mine.FirstOrDefault(spelled.Contains);
        if (kept != null) return kept;

        if (recorded != null && !others.Contains(ModFolderReconciler.PathKey(recorded))) return recorded;

        others.UnionWith(recordedForOthers);
        bool Free(string path) =>
            !others.Contains(ModFolderReconciler.PathKey(path)) && !(unused && Directory.Exists(path));

        if (Directory.Exists(legacy) && Free(legacy)) return legacy;

        var candidate = portable;
        for (int i = 1; !Free(candidate); i++) candidate = $"{portable} ({i})";
        return candidate;
    }
}
