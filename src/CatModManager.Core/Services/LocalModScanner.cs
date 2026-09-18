using System;
using System.Collections.Generic;
using System.IO;
using CatModManager.PluginSdk;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

public class LocalModScanner : IModScanner
{
    private readonly IFileService _fileService;
    private readonly IReadOnlyCollection<IManagedPath> _managed;

    /// <summary>
    /// Which entries are ours rather than the user's is answered by whoever creates them. The mods
    /// folder is written to by more than the user — an install in progress lives there — and a
    /// scanner that recognized those by name would hold a copy of a convention it does not own, to
    /// be silently wrong the day the other side changes it.
    /// </summary>
    public LocalModScanner(IFileService fileService, IEnumerable<IManagedPath>? managedPaths = null)
    {
        _fileService = fileService;
        _managed = managedPaths?.ToArray() ?? [];
    }

    public async Task<IEnumerable<Mod>> ScanDirectoryAsync(string directoryPath)
    {
        if (!_fileService.DirectoryExists(directoryPath)) 
            return Enumerable.Empty<Mod>();

        var mods = new List<Mod>();
        
        try
        {
            await Task.Run(() =>
            {
                foreach (var dir in Directory.EnumerateDirectories(directoryPath).Where(d => !IsOurs(d)))
                    mods.Add(new Mod(Path.GetFileName(dir), dir, mods.Count, "Uncategorized"));
            });
        }
        catch { }

        return mods;
    }

    /// <summary>Claimed by one of us, or hidden by the user — either way, not a mod on offer.</summary>
    private bool IsOurs(string path)
    {
        foreach (var owner in _managed)
            if (owner.Owns(path)) return true;

        try { return File.GetAttributes(path).HasFlag(FileAttributes.Hidden); }
        catch { return false; }
    }
}
