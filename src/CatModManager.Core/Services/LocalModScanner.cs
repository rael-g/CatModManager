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
    private readonly IModParser _parser;
    private readonly IFileService _fileService;
    private readonly IArchiveExtractor _extractor;
    private readonly IReadOnlyCollection<IManagedPath> _managed;

    /// <summary>
    /// Two questions the scanner does not answer itself.
    ///
    /// Which files count as installable mods is the extractor's answer: listing something it cannot
    /// open gives the user a row that fails only when clicked.
    ///
    /// Which entries are ours rather than the user's is answered by whoever creates them. The mods
    /// folder is written to by more than the user — an install in progress lives there — and a
    /// scanner that recognized those by name would hold a copy of a convention it does not own, to
    /// be silently wrong the day the other side changes it.
    /// </summary>
    public LocalModScanner(IModParser parser, IFileService fileService, IArchiveExtractor extractor,
                           IEnumerable<IManagedPath>? managedPaths = null)
    {
        _parser = parser;
        _fileService = fileService;
        _extractor = extractor;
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
                {
                    var mod = _parser.ParseModInfo(dir);
                    if (mod == null)
                    {
                        string name = Path.GetFileName(dir);
                        mod = new Mod(name, dir, mods.Count, false, "Uncategorized");
                    }
                    
                    // Check for incomplete installation marker
                    if (File.Exists(Path.Combine(dir, ".cmm_incomplete")))
                    {
                        mod.IsBroken = true;
                        mod.Name = "[INCOMPLETE] " + mod.Name;
                    }

                    mods.Add(mod);
                }

                foreach (var file in Directory.EnumerateFiles(directoryPath, "*.*")
                    .Where(f => !IsOurs(f) && _extractor.CanOpen(f)))
                {
                    var mod = _parser.ParseModInfo(file);
                    if (mod != null) mods.Add(mod);
                    else
                    {
                        string name = Path.GetFileNameWithoutExtension(file);
                        mods.Add(new Mod(name, file, mods.Count, true, "Uncategorized"));
                    }
                }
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
