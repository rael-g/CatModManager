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

    public Task RecordAsync(long gameId, Mod mod, InstallData data) => store.SaveAsync(gameId, mod, data);
}
