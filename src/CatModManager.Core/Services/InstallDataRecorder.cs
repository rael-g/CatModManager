using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>What an install records about itself.</summary>
public sealed class InstallDataRecorder(IInstallDataStore store, PackageHasher packages)
{
    /// <summary>Reads the package off the caller's thread, unless its hashes are already known.</summary>
    public Task<InstallPackage> IdentifyAsync(string packagePath, CancellationToken ct) =>
        packages.IdentifyAsync(packagePath, ct);

    public IReadOnlyList<StoredMod> ModsOf(long gameId) => store.ModsOf(gameId);

    public Task<IReadOnlyDictionary<string, IReadOnlyList<InstallData>>> LoadAllAsync(long gameId) =>
        store.LoadAllAsync(gameId);

    public Task<IReadOnlyList<InstallData>> LoadAsync(long gameId, string modRootPath) =>
        store.LoadAsync(gameId, modRootPath);

    /// <summary>
    /// Records an install that has just copied its files into the mod's folder, in place of what the
    /// mod had, or after it when the package joined the mod.
    /// </summary>
    public async Task RecordAsync(long gameId, Mod mod, InstallData data, bool join = false)
    {
        if (!join)
        {
            await store.SaveAsync(gameId, mod, Stamped(mod, data));
            return;
        }

        // What was there before has to stay first, even when nothing is known about it.
        if ((await store.LoadAsync(gameId, mod.ModRootPath)).Count == 0)
            await store.SaveAsync(gameId, mod, new InstallData());

        await store.AppendAsync(gameId, mod, Stamped(mod, data));
    }

    private static InstallData Stamped(Mod mod, InstallData data) => data with
    {
        InstalledAt = DateTimeOffset.UtcNow,
        Files = data.Result?
            .Select(move => move.Destination)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (Path: path, File: new FileInfo(ModFiles.FullPath(mod.ModRootPath, path))))
            .Where(f => f.File.Exists)
            .Select(f => new InstalledFile(f.Path, f.File.Length, f.File.LastWriteTimeUtc.Ticks))
            .ToList(),
    };
}
