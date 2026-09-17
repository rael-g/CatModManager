using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Vfs;

/// <summary>
/// Orchestrates mod files into a virtual view and mounts them via a low-level driver.
/// Implements IFileSystem to satisfy driver requirements by delegating to an internal backend.
/// </summary>
public class CatVirtualFileSystem : IVirtualFileSystem, IFileSystem
{
    private readonly IConflictResolver  _resolver;
    private readonly IFileSystemDriver  _driver;
    
    private ModFileSystemBackend? _backend;

    public bool IsMounted => _driver.IsMounted;

    /// <summary>
    /// What actually touched the folder. Exposed for the survey that has to pool every mount point's
    /// reverted paths before it can say which of what is left is not ours.
    /// </summary>
    public IFileSystemDriver Driver => _driver;

    /// <summary>Where this instance was mounted, kept after unmounting so the survey can name it.</summary>
    public string? MountPoint { get; private set; }

    public event EventHandler<string>? ErrorOccurred;

    public CatVirtualFileSystem(IConflictResolver resolver, IFileSystemDriver driver)
    {
        _resolver = resolver;
        _driver   = driver;
    }

    public void Mount(string gameFolderPath, List<Mod> activeMods)
        => MountPrepared(gameFolderPath, BuildFileMap(gameFolderPath, activeMods, null));

    /// <summary>
    /// Resolves the mods into the map of what this mount point would deploy, without touching the
    /// filesystem. Split out from <see cref="Mount"/> so the orchestrator can hold every mount
    /// point's map at once and settle the overlaps between them before anything is linked. Two
    /// mount points resolving to the same file would otherwise each deploy and each keep its own
    /// backup, and the second backup would capture the first one's mod file as the original.
    /// </summary>
    /// <param name="owners">
    /// Filled, when given, with the mod each key came from, keyed the way the returned map is.
    /// </param>
    public Dictionary<string, IFileSource> BuildFileMap(
        string gameFolderPath, List<Mod> activeMods, IReadOnlyCollection<string>? excludedPaths,
        IDictionary<string, Mod>? owners = null)
    {
        var rawOwners = owners == null
            ? null
            : new Dictionary<string, Mod>(StringComparer.OrdinalIgnoreCase);

        // MountPoint is now implicitly gameFolderPath (already resolved by orchestrator)
        var rawMap = _resolver.ResolveConflicts(activeMods, gameFolderPath, null, excludedPaths, rawOwners);

        var fileMap = new Dictionary<string, IFileSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in rawMap)
        {
            string cleanKey = kvp.Key.Replace('/', '\\').Trim('\\');
            if (string.IsNullOrEmpty(cleanKey)) continue;

            fileMap[cleanKey] = kvp.Value;

            if (rawOwners != null && rawOwners.TryGetValue(kvp.Key, out var owner))
                owners![cleanKey] = owner;
        }
        return fileMap;
    }

    public void MountPrepared(string gameFolderPath, Dictionary<string, IFileSource> fileMap)
    {
        if (IsMounted) return;

        try
        {
            _backend    = new ModFileSystemBackend(fileMap);
            MountPoint  = gameFolderPath;
            _driver.Mount(gameFolderPath, this);
        }
        catch (Exception ex)
        {
            ReleaseBackend();
            ErrorOccurred?.Invoke(this, ex.Message);
            throw;
        }
    }

    public void Unmount()
    {
        ReleaseBackend();
        _driver.Unmount();
    }

    private void ReleaseBackend() => _backend = null;

    public void Dispose() => _driver.Dispose();

    // ── IFileSystem Delegation ──────────────────────────────────────────────

    public FileSystemNodeInfo? GetInfo(string path) => _backend?.GetInfo(path);
    public IEnumerable<string> ReadDirectory(string path) => _backend?.ReadDirectory(path) ?? Enumerable.Empty<string>();
    public Stream? OpenFile(string path) => _backend?.OpenFile(path);
    public string? GetPhysicalPath(string path) => _backend?.GetPhysicalPath(path);
}
