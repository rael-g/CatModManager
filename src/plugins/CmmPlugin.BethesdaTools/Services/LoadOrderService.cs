using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Models;

namespace CmmPlugin.BethesdaTools.Services;

/// <summary>Which ESP/ESM/ESL a game can see, and its plugins.txt.</summary>
public class LoadOrderService
{
    private static readonly HashSet<string> _pluginExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".esp", ".esm", ".esl" };

    private readonly IPluginLogger _log;
    private readonly IFileService _fileService;

    public LoadOrderService(IPluginLogger log, IFileService fileService)
    {
        _log = log;
        _fileService = fileService;
    }

    /// <summary>Every plugin the load order may list: the Data folder and the enabled mods, less the game's own.</summary>
    public HashSet<string> Installed(string? dataFolderPath, IEnumerable<IModInfo>? activeMods,
                                     BethesdaGame? game = null)
    {
        var mods = (activeMods ?? Enumerable.Empty<IModInfo>())
            .Where(m => _fileService.DirectoryExists(m.ModRootPath))
            .ToList();

        var dataPlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(dataFolderPath))
            dataPlugins.UnionWith(ScanForPlugins(dataFolderPath));

        var discovered = new HashSet<string>(dataPlugins, StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods.Where(m => m.IsEnabled))
            discovered.UnionWith(ScanForPlugins(mod.ModRootPath));

        var official = GameOwned(dataPlugins, mods, game);
        discovered.ExceptWith(official);

        _log.Log($"[BethesdaTools] {discovered.Count} plugins found " +
                 $"({official.Count} game-owned plugins ignored).");
        return discovered;
    }

    /// <summary>
    /// The plugins in the Data folder that none of <paramref name="mods"/> provides: the game's, its
    /// downloads and what the user put there by hand.
    /// </summary>
    public HashSet<string> Unmanaged(string? dataFolderPath, IEnumerable<IModInfo> mods)
    {
        var unmanaged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(dataFolderPath))
            unmanaged.UnionWith(ScanForPlugins(dataFolderPath));

        foreach (var mod in mods.Where(m => _fileService.DirectoryExists(m.ModRootPath)))
            unmanaged.ExceptWith(ScanForPlugins(mod.ModRootPath));

        return unmanaged;
    }

    public HashSet<string> Brought(IEnumerable<string> modFolders)
    {
        var brought = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in modFolders.Where(_fileService.DirectoryExists))
            brought.UnionWith(ScanForPlugins(folder));
        return brought;
    }

    /// <summary>
    /// Plugins the game itself brings, which the load order must not touch: anything in the Data
    /// folder that no active mod also provides, plus the game's declared masters.
    /// </summary>
    private HashSet<string> GameOwned(HashSet<string> dataPlugins, List<IModInfo> mods, BethesdaGame? game)
    {
        var modProvided = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
            modProvided.UnionWith(ScanForPlugins(mod.ModRootPath));

        var official = new HashSet<string>(
            dataPlugins.Where(p => !modProvided.Contains(p)), StringComparer.OrdinalIgnoreCase);
        if (game != null)
            official.UnionWith(game.Masters);

        return official;
    }

    /// <summary>What plugins.txt says, empty when there is none and null when it cannot be read.</summary>
    public List<PluginState>? Read(string pluginsTextPath, bool useStarFormat)
    {
        if (!_fileService.FileExists(pluginsTextPath)) return [];

        string[] lines;
        try { lines = _fileService.ReadAllLines(pluginsTextPath); }
        catch (Exception ex)
        {
            _log.LogError("[BethesdaTools] Failed to read plugins.txt", ex);
            return null;
        }

        var ordered = new List<PluginState>();
        foreach (var line in lines)
        {
            string trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;

            bool starred = trimmed.StartsWith('*');
            string name = starred ? trimmed[1..] : trimmed;

            if (_pluginExtensions.Contains(Path.GetExtension(name)))
                ordered.Add(new PluginState(name, starred || !useStarFormat));
        }

        return ordered;
    }

    /// <summary>
    /// Writes plugins.txt. Skyrim SE / Fallout 4 / Starfield mark enabled entries with a leading '*'
    /// and list disabled ones unprefixed. Older engines (Oblivion, FO3/NV, Skyrim LE) have no
    /// disabled representation at all: the file lists enabled plugins only.
    /// </summary>
    public bool Write(string pluginsTextPath, IReadOnlyList<PluginState> plugins, bool useStarFormat)
    {
        try
        {
            var lines = useStarFormat
                ? plugins.Select(p => p.Enabled ? $"*{p.Name}" : p.Name)
                : plugins.Where(p => p.Enabled).Select(p => p.Name);

            string? dir = Path.GetDirectoryName(pluginsTextPath);
            if (!string.IsNullOrEmpty(dir))
                _fileService.CreateDirectory(dir);

            _fileService.WriteAllLines(pluginsTextPath, lines.ToArray());
            _log.Log($"[BethesdaTools] plugins.txt written: {plugins.Count(p => p.Enabled)} active plugins.");
            return true;
        }
        catch (Exception ex)
        {
            _log.LogError("[BethesdaTools] Failed to write plugins.txt", ex);
            return false;
        }
    }

    /// <summary>
    /// Plugins live at the root of a mod folder (the VFS mounts the mod root as Data/), but plenty
    /// of archives ship them one level down under "Data/" and get installed that way, so check both.
    ///
    /// The name is matched case-insensitively even where the filesystem is not: an archive that
    /// spells it "data" is as common as one that spells it "Data", and joining the literal name
    /// misses it on Linux. Missing it does not merely hide the plugin: a plugin no managed mod
    /// appears to provide is taken for one of the game's own and filtered out on purpose.
    /// </summary>
    private IEnumerable<string> ScanForPlugins(string folder)
    {
        var found = ScanFolder(folder);

        foreach (var sub in GetDirectoriesSafe(folder))
            if (string.Equals(Path.GetFileName(sub), "Data", StringComparison.OrdinalIgnoreCase))
                found = found.Concat(ScanFolder(sub));

        return found;
    }

    private string[] GetDirectoriesSafe(string folder)
    {
        if (!_fileService.DirectoryExists(folder)) return Array.Empty<string>();
        try { return _fileService.GetDirectories(folder); }
        catch { return Array.Empty<string>(); }
    }

    private IEnumerable<string> ScanFolder(string folder)
    {
        if (!_fileService.DirectoryExists(folder)) return Array.Empty<string>();

        try
        {
            return _fileService.GetFiles(folder, "*")
                .Where(f => _pluginExtensions.Contains(Path.GetExtension(f)))
                .Select(Path.GetFileName)
                .OfType<string>();
        }
        catch { return Array.Empty<string>(); }
    }
}
