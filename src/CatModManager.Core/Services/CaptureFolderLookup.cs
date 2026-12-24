using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>
/// Which folder a profile captures into at a mount point. A capture folder belongs to one profile,
/// by id. One nobody was recorded for goes to the first profile that needs it, and that is recorded.
/// </summary>
internal sealed class CaptureFolderLookup(
    IProfileService profiles, IOverwriteRegistry overwrites, IHardlinkStateStore store)
{
    /// <summary>Names that differ only in case are one folder on NTFS and exFAT libraries.</summary>
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    /// <param name="unused">The folder must not be on disk either, because it is about to be written over.</param>
    public async Task<string> FindAsync(string modsFolder, MountOwner owner, string mountPointId, bool unused)
    {
        long me       = await IdOfAsync(owner);
        var  library  = ModFolderReconciler.PathKey(modsFolder);
        var  captures = (await overwrites.LoadAsync(owner.GameId))
            .Where(c => c.Value == mountPointId && Path.GetDirectoryName(c.Key) == library)
            .Select(c => c.Key)
            .ToList();
        var owners = (await overwrites.OwnersAsync()).ToLookup(o => o.Path, o => o.ProfileId, Names);

        var legacy   = OverwriteFolder.LegacyPathFor(modsFolder, owner.ProfileName, mountPointId);
        var portable = Path.Combine(modsFolder, OverwriteFolder.NameFor(owner.ProfileName, mountPointId));
        var spelled  = new HashSet<string>(
            [ModFolderReconciler.PathKey(legacy), ModFolderReconciler.PathKey(portable)], StringComparer.Ordinal);

        List<string>? listed = null;
        async Task<List<string>> ListedByMeAsync() => listed ??= me == 0 ? [] : await PathsOfAsync(me);

        var recordedMine = captures.Where(p => me != 0 && owners[p].Contains(me)).ToList();
        if (recordedMine.Count > 0)
        {
            if (recordedMine.Count == 1) return recordedMine[0];

            var held = await ListedByMeAsync();
            return recordedMine.OrderByDescending(held.Contains).ThenByDescending(spelled.Contains).First();
        }

        var mountedByOthers = new HashSet<string>(Names);
        string? mountedByMe = null;
        foreach (var mountPoint in store.StartedMounts())
        {
            if (store.CaptureTargetOf(mountPoint) is not { } target) continue;
            if (store.OwnerOf(mountPoint) is not { } by) continue;

            if (!by.Matches(owner)) mountedByOthers.Add(ModFolderReconciler.PathKey(target.Root));
            else if (target.MountPointId == mountPointId) mountedByMe = target.Root;
        }

        bool Anothers(string path) =>
            owners[path].Any(id => id != me) || mountedByOthers.Contains(path);

        if (mountedByMe != null && !Anothers(ModFolderReconciler.PathKey(mountedByMe))) return mountedByMe;

        var ownerless = captures.Where(p => !owners[p].Any()).ToList();
        if (ownerless.Count > 0)
        {
            var held = await ListedByMeAsync();
            var kept = ownerless.Where(held.Contains).OrderByDescending(spelled.Contains).FirstOrDefault();
            if (kept != null) return await ClaimAsync(kept);
        }

        var onDisk = Directory.Exists(modsFolder)
            ? Directory.EnumerateDirectories(modsFolder).Select(ModFolderReconciler.PathKey).ToLookup(p => p, Names)
            : Array.Empty<string>().ToLookup(p => p, Names);
        HashSet<string>? listedByAnyone = null;

        var candidate = Directory.Exists(legacy) ? legacy : portable;
        for (int i = 0; ; candidate = i == 0 ? portable : $"{portable} ({i})", i++)
        {
            var key = ModFolderReconciler.PathKey(candidate);
            if (Anothers(key)) continue;
            if (!onDisk.Contains(key)) return candidate;
            if (unused) continue;

            // A folder under exactly this profile's name that nobody has: listing it failed.
            if (!spelled.Contains(key) || !onDisk[key].Contains(key, StringComparer.Ordinal) || owners[key].Any())
                continue;
            listedByAnyone ??= await ListedByAnyoneAsync();
            if (!listedByAnyone.Contains(key)) return await ClaimAsync(candidate);
        }

        async Task<string> ClaimAsync(string path)
        {
            if (me != 0) await overwrites.RegisterAsync(owner.GameId, path, mountPointId, me);
            return path;
        }
    }

    private async Task<long> IdOfAsync(MountOwner owner) =>
        owner.ProfileId != 0
            ? owner.ProfileId
            : (await profiles.ListProfilesAsync(owner.GameId))
                .FirstOrDefault(p => p.Name == owner.ProfileName)?.Id ?? 0;

    private async Task<List<string>> PathsOfAsync(long profileId) =>
        (await profiles.LoadProfileAsync(profileId))?.Mods
            .Select(m => ModFolderReconciler.PathKey(m.ModRootPath))
            .ToList() ?? [];

    private async Task<HashSet<string>> ListedByAnyoneAsync()
    {
        var paths = new HashSet<string>(Names);
        foreach (var summary in await profiles.ListAllProfilesAsync())
            paths.UnionWith(await PathsOfAsync(summary.Id));
        return paths;
    }
}
