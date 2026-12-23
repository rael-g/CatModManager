using System;
using System.Collections.Generic;
using System.IO;
using CatModManager.PluginSdk;
using CmmPlugin.REEngine.Models;

namespace CmmPlugin.REEngine.Services;

/// <summary>Detects RE Engine games.</summary>
public static class ReEngineDetector
{
    /// <summary>
    /// The archive every RE Engine game ships its content in. Its presence is what makes a folder an
    /// RE Engine game — the titles below only put a name to one.
    /// </summary>
    private const string EngineArchive = "re_chunk_000.pak";

    /// <summary>
    /// Titles someone has looked at, which is not the same as titles supported. A game missing here
    /// is still detected; it is only nameless.
    /// </summary>
    private static readonly KnownExecutables<ReEngineGame> _known = new(
        new Dictionary<string, ReEngineGame>
        {
            ["re2"]                = new("re2r",       "Resident Evil 2"),
            ["re3"]                = new("re3r",       "Resident Evil 3"),
            ["re7"]                = new("re7",        "Resident Evil 7"),
            ["re8"]                = new("re_village", "Resident Evil Village"),
            ["re4"]                = new("re4r",       "Resident Evil 4"),
            ["re9"]                = new("re9",        "Resident Evil 9"),
            ["DevilMayCry5"]       = new("dmc5",       "Devil May Cry 5"),
            ["MonsterHunterRise"]  = new("mh_rise",    "Monster Hunter Rise"),
            ["MonsterHunterWilds"] = new("mh_wilds",   "Monster Hunter Wilds"),
            ["DD2"]                = new("dd2",        "Dragon's Dogma 2"),
            ["StreetFighter6"]     = new("sf6",        "Street Fighter 6"),
        });

    /// <param name="gameFolder">
    /// The install folder CMM has configured for the profile. Checked because the configured
    /// executable is not always the game: it can be a launcher, a script, or a bare command with no
    /// directory at all when the game is started through a wrapper.
    /// </param>
    public static ReEngineGame? Detect(string? executablePath, string? gameFolder = null)
    {
        var exeFolder = KnownExecutables<ReEngineGame>.ExecutableFolder(executablePath);

        return _known.Find(executablePath, gameFolder)
            ?? Unnamed(gameFolder, executablePath)
            ?? Unnamed(exeFolder, executablePath);
    }

    /// <summary>
    /// An RE Engine game the table has never heard of — a Capcom release newer than this build.
    /// Everything the plugin does with loose files works on it, so it is recognised and named after
    /// whatever the user is launching.
    /// </summary>
    private static ReEngineGame? Unnamed(string? dir, string? executablePath)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        if (!File.Exists(Path.Combine(dir, EngineArchive))) return null;

        var name = string.IsNullOrEmpty(executablePath)
            ? Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar))
            : Path.GetFileNameWithoutExtension(executablePath);

        return new ReEngineGame(name.ToLowerInvariant(), name);
    }
}

