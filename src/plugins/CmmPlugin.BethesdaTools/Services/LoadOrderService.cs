using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Models;

namespace CmmPlugin.BethesdaTools.Services;

/// <summary>
/// Manages the ESP/ESM/ESL load order for Bethesda games.
/// Merges entries from active mods, base game Data folder, and the existing plugins.txt.
/// </summary>
public class LoadOrderService
{
    private static readonly HashSet<string> _pluginExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".esp", ".esm", ".esl" };

    private readonly IPluginLogger _log;
    private readonly IFileService _fileService;

    public ObservableCollection<EspEntry> Entries { get; } = new();

    public LoadOrderService(IPluginLogger log, IFileService fileService)
    {
        _log = log;
        _fileService = fileService;
    }

    /// <summary>
    /// Rebuilds the load order from disk + active mods.
    /// Order of precedence: existing plugins.txt (preserves user's load order), then new files at end.
    /// </summary>
    public void Refresh(string? dataFolderPath, string? pluginsTextPath, IEnumerable<IModInfo>? activeMods,
                        BethesdaGame? game = null)
    {
        var mods = (activeMods ?? Enumerable.Empty<IModInfo>())
            .Where(m => _fileService.DirectoryExists(m.ModRootPath))
            .ToList();

        var dataPlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(dataFolderPath))
            dataPlugins.UnionWith(ScanForPlugins(dataFolderPath));

        var official   = GameOwned(dataPlugins, mods, game);
        var discovered = Discover(dataPlugins, mods, official);
        var merged     = Merge(discovered,
                                 ReadPluginsText(pluginsTextPath, game?.UsesStarFormat ?? true));

        Rebuild(merged);

        _log.Log($"[BethesdaTools] Load order refreshed: {Entries.Count} plugins found " +
                 $"({official.Count} game-owned plugins ignored).");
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

    /// <summary>Every plugin the load order may list: the Data folder and the enabled mods, less the game's own.</summary>
    private HashSet<string> Discover(HashSet<string> dataPlugins, List<IModInfo> mods, HashSet<string> official)
    {
        var discovered = new HashSet<string>(dataPlugins, StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods.Where(m => m.IsEnabled))
            discovered.UnionWith(ScanForPlugins(mod.ModRootPath));

        discovered.ExceptWith(official);
        return discovered;
    }

    /// <summary>The order and enabled state the user already has on disk. Empty when there is no file yet.</summary>
    private List<(string FileName, bool IsEnabled)> ReadPluginsText(
        string? pluginsTextPath, bool useStarFormat)
    {
        var ordered = new List<(string FileName, bool IsEnabled)>();
        if (string.IsNullOrEmpty(pluginsTextPath) || !_fileService.FileExists(pluginsTextPath))
            return ordered;

        foreach (var line in _fileService.ReadAllLines(pluginsTextPath))
        {
            string trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;

            bool starred = trimmed.StartsWith('*');
            bool enabled = starred || !useStarFormat;
            string name = starred ? trimmed[1..] : trimmed;

            if (_pluginExtensions.Contains(Path.GetExtension(name)))
                ordered.Add((name, enabled));
        }

        return ordered;
    }

    /// <summary>
    /// The order already on disk, untouched, with whatever is new inserted into it.
    ///
    /// **Nothing that is already ordered gets reordered.** Whoever sorted the list — LOOT, or the
    /// user dragging rows — is the one who decided, and a refresh that quietly improved on them
    /// would make every sort a suggestion.
    ///
    /// A plugin nobody has ordered yet still has to land somewhere: new masters go after the last
    /// master, because the engine rejects a master that sorts below a regular plugin, and everything
    /// else goes at the end.
    /// </summary>
    private static List<(string FileName, bool IsEnabled)> Merge(
        HashSet<string> discovered, List<(string FileName, bool IsEnabled)> ordered)
    {
        var seen   = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<(string FileName, bool IsEnabled)>();

        foreach (var (name, enabled) in ordered)
        {
            if (!discovered.Contains(name)) continue;
            merged.Add((name, enabled));
            seen.Add(name);
        }

        var added = discovered.Where(d => !seen.Contains(d))
                              .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                              .ToList();

        int afterLastMaster = merged.FindLastIndex(m => IsMaster(m.FileName)) + 1;

        foreach (var name in added.Where(a => IsMaster(a)))
            merged.Insert(afterLastMaster++, (name, true));

        foreach (var name in added.Where(a => !IsMaster(a)))
            merged.Add((name, true));

        return merged;
    }

    private void Rebuild(List<(string FileName, bool IsEnabled)> merged)
    {
        Entries.Clear();
        for (int i = 0; i < merged.Count; i++)
            Entries.Add(new EspEntry(merged[i].FileName, merged[i].IsEnabled, i));
    }

    /// <summary>
    /// Writes the current load order back to plugins.txt.
    /// Skyrim SE / Fallout 4 / Starfield mark enabled entries with a leading '*' and list disabled
    /// ones unprefixed. Older engines (Oblivion, FO3/NV, Skyrim LE) have no disabled representation
    /// at all — the file lists enabled plugins only, so disabled entries are simply omitted.
    /// </summary>
    public void Save(string pluginsTextPath, bool useStarFormat)
    {
        try
        {
            var lines = useStarFormat
                ? Entries.Select(e => e.IsEnabled ? $"*{e.FileName}" : e.FileName)
                : Entries.Where(e => e.IsEnabled).Select(e => e.FileName);

            string? dir = Path.GetDirectoryName(pluginsTextPath);
            if (!string.IsNullOrEmpty(dir))
                _fileService.CreateDirectory(dir);
            
            _fileService.WriteAllLines(pluginsTextPath, lines.ToArray());
            _log.Log($"[BethesdaTools] plugins.txt written: {Entries.Count(e => e.IsEnabled)} active plugins.");
        }
        catch (Exception ex)
        {
            _log.LogError("[BethesdaTools] Failed to write plugins.txt", ex);
        }
    }

    public void RecalculateOrder()
    {
        for (int i = 0; i < Entries.Count; i++)
            Entries[i].LoadOrder = i;
    }

    private static bool IsMaster(string fileName) =>
        fileName.EndsWith(".esm", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Plugins live at the root of a mod folder (the VFS mounts the mod root as Data/), but plenty
    /// of archives ship them one level down under "Data/" and get installed that way, so check both.
    ///
    /// The name is matched case-insensitively even where the filesystem is not: an archive that
    /// spells it "data" is as common as one that spells it "Data", and joining the literal name
    /// misses it on Linux. Missing it does not merely hide the plugin — a plugin no managed mod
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
