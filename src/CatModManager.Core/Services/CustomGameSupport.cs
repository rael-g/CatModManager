using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nett;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

public class GameDefinition
{
    public string GameId { get; set; } = "unknown";
    public string DisplayName { get; set; } = "Unknown Game";

    /// <summary>Nexus Mods game domain (e.g. "skyrimspecialedition"). Used by the NexusMods plugin.</summary>
    public string NexusDomain { get; set; } = "";
    /// <summary>Steam App ID. Used for future Steam integration.</summary>
    public int SteamAppId { get; set; } = 0;

    /// <summary>Relative path inside the game folder where the VFS mounts (e.g. "Data" or "LiesofP\Content\Paks\~mods").</summary>
    public string DataSubFolder { get; set; } = "";

    public string[] RequiredFiles { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Optional glob pattern for locating save files (used by SaveManager plugin).
    ///
    /// Must appear <em>before</em> the first <c>[[MountPoints]]</c> header in the TOML. Every bare
    /// key after an array-of-tables header belongs to that table, so a definition ending with this
    /// key silently makes it a field of the last mount point instead of the game — which is exactly
    /// what every shipped definition did, leaving the Save Manager with zero games to manage.
    /// <see cref="FindSaveFolderPattern"/> recovers the misplaced case for hand-written files.
    /// </summary>
    public string SaveFolderPattern { get; set; } = "";

    /// <summary>
    /// Predefined mount points for this game (from TOML).
    /// The first entry is the default install target.
    /// </summary>
    public List<MountPointDef> MountPoints { get; set; } = new();
}

public class CustomGameSupport : IGameSupport
{
    private readonly GameDefinition _def;

    public string GameId => _def.GameId;
    public string DisplayName => _def.DisplayName;
    public string? NexusDomain => string.IsNullOrEmpty(_def.NexusDomain) ? null : _def.NexusDomain;
    public int SteamAppId => _def.SteamAppId;
    public string DataSubFolder => _def.DataSubFolder;
    public string[] RequiredFiles => _def.RequiredFiles;

    public IReadOnlyList<MountPointDef> GameDefinedMountPoints
    {
        get
        {
            if (_def.MountPoints.Count > 0)
                return _def.MountPoints.Select(mp => new MountPointDef(mp.Id, mp.Name, mp.Path, isGameDefined: true)).ToList();

            // Fallback: Create a default mount point from the legacy DataSubFolder property.
            return [new MountPointDef("default", "Default", _def.DataSubFolder, isGameDefined: true)];
        }
    }

    public CustomGameSupport(GameDefinition def) => _def = def;

    public bool CanSupport(string gameExecutablePath)
    {
        if (string.IsNullOrEmpty(gameExecutablePath)) return false;
        var dir = Path.GetDirectoryName(gameExecutablePath);
        if (string.IsNullOrEmpty(dir)) return false;

        foreach (var file in _def.RequiredFiles)
        {
            if (!File.Exists(Path.Combine(dir, file)) && !Directory.Exists(Path.Combine(dir, file)))
                return false;
        }
        return true;
    }

    public string GetLaunchArguments(IEnumerable<Mod> activeMods) => "";

    /// <summary>
    /// The definition in <paramref name="filePath"/>, or null when the file is not there.
    ///
    /// Throws when the file is there and cannot be read: a definition the user wrote and that does
    /// not parse is the caller's to report, and the caller is the one holding the log.
    /// </summary>
    public static CustomGameSupport? LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        var toml = File.ReadAllText(filePath);
        var def = Toml.ReadString<GameDefinition>(toml);
        return def != null ? new CustomGameSupport(def) : null;
    }
}
