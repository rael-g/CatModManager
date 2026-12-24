using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

/// <summary>
/// The origins plugins see, and the hashes still owed to packages recorded without them.
/// </summary>
public sealed class ModOrigins(IInstallDataStore store, PackageHasher packages, ILogService log) : IModOrigins
{
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public IReadOnlyList<InstalledOrigin> From(string source) => store.OriginsOf(source);

    public async Task Adopt(IReadOnlyList<AdoptedOrigin> origins)
    {
        await store.AdoptAsync(origins);
        _ = HashOwedPackagesAsync();
    }

    /// <summary>
    /// Reads, one at a time, each package that is still in the downloads folder of its game and has
    /// no hashes yet. Nothing has to wait for it: what it does not reach is owed at the next start.
    /// </summary>
    public async Task HashOwedPackagesAsync()
    {
        await _oneAtATime.WaitAsync();
        try
        {
            foreach (var owed in await Task.Run(store.PackagesWithoutHashes))
            {
                var path = Path.Combine(owed.DownloadsFolder, owed.FileName);
                if (!File.Exists(path)) continue;

                try { await store.SetPackageAsync(owed.ModId, owed.Position, await packages.IdentifyAsync(path)); }
                catch (Exception ex) { log.LogError($"Could not read the package {owed.FileName}", ex); }
            }
        }
        catch (Exception ex) { log.LogError("Could not hash the packages of installed mods", ex); }
        finally { _oneAtATime.Release(); }
    }
}
