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

    /// <summary>
    /// Which files count as installable mods is the extractor's answer, not the scanner's: listing
    /// something it cannot open gives the user a row that fails only when clicked.
    /// </summary>
    public LocalModScanner(IModParser parser, IFileService fileService, IArchiveExtractor extractor)
    {
        _parser = parser;
        _fileService = fileService;
        _extractor = extractor;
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
                foreach (var dir in Directory.EnumerateDirectories(directoryPath).Where(d => !IsHidden(d)))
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
                    .Where(f => !IsHidden(f) && _extractor.CanOpen(f)))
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

    /// <summary>
    /// Whether an entry is hidden, and so not something the user put here to be installed.
    ///
    /// This is what keeps an install in progress out of the list: <see cref="TempWorkspace"/>
    /// extracts into the mods folder itself, and a partial mod offered as installable is one the
    /// user clicks and the installer then deletes underneath them.
    ///
    /// Both conventions, because the two disagree by platform: a leading dot hides nothing on
    /// Windows, and the attribute is not set by anything on Linux.
    /// </summary>
    private static bool IsHidden(string path)
    {
        if (Path.GetFileName(path).StartsWith('.')) return true;

        try { return File.GetAttributes(path).HasFlag(FileAttributes.Hidden); }
        catch { return false; }
    }
}
