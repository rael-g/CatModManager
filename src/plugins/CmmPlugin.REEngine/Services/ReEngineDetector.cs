using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using CmmPlugin.REEngine.Models;

namespace CmmPlugin.REEngine.Services;

/// <summary>Detects RE Engine games and probes for REFramework installation.</summary>
public static class ReEngineDetector
{
    /// <summary>
    /// The archive every RE Engine game ships its content in. Its presence is what makes a folder an
    /// RE Engine game — the titles below only put a name to one.
    /// </summary>
    private const string EngineArchive = "re_chunk_000.pak";

    /// <summary>
    /// Titles someone has looked at, which is not the same as titles supported. A game missing here
    /// is still detected; it is only nameless, and nothing is claimed about its REFramework support.
    /// </summary>
    private static readonly Dictionary<string, ReEngineGame> _byExe =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["re2.exe"]                 = new("re2r",       "Resident Evil 2",       true),
            ["re3.exe"]                 = new("re3r",       "Resident Evil 3",       true),
            ["re7.exe"]                 = new("re7",        "Resident Evil 7",       true),
            ["re8.exe"]                 = new("re_village", "Resident Evil Village", true),
            ["re4.exe"]                 = new("re4r",       "Resident Evil 4",       true),
            ["re9.exe"]                 = new("re9",        "Resident Evil 9",       true),
            ["DevilMayCry5.exe"]        = new("dmc5",       "Devil May Cry 5",       true),
            ["MonsterHunterRise.exe"]   = new("mh_rise",    "Monster Hunter Rise",   true),
            ["MonsterHunterWilds.exe"]  = new("mh_wilds",   "Monster Hunter Wilds",  true),
            ["DD2.exe"]                 = new("dd2",        "Dragon's Dogma 2",      true),
            ["StreetFighter6.exe"]      = new("sf6",        "Street Fighter 6",      false),
        };

    /// <param name="gameFolder">
    /// The install folder CMM has configured for the profile. Checked because the configured
    /// executable is not always the game: it can be a launcher, a script, or a bare command with no
    /// directory at all when the game is started through a wrapper.
    /// </param>
    public static ReEngineGame? Detect(string? executablePath, string? gameFolder = null)
    {
        if (!string.IsNullOrEmpty(executablePath)
            && _byExe.TryGetValue(Path.GetFileName(executablePath), out var byName))
            return byName;

        var exeFolder = string.IsNullOrEmpty(executablePath) ? null : Path.GetDirectoryName(executablePath);

        return FindInFolder(gameFolder)
            ?? FindInFolder(exeFolder)
            ?? Unnamed(gameFolder, executablePath)
            ?? Unnamed(exeFolder, executablePath);
    }

    /// <summary>Looks for any known game executable sitting directly in <paramref name="dir"/>.</summary>
    private static ReEngineGame? FindInFolder(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return null;

        foreach (var (knownExe, knownGame) in _byExe)
            if (File.Exists(Path.Combine(dir, knownExe)))
                return knownGame;

        return null;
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

        return new ReEngineGame(name.ToLowerInvariant(), name, null);
    }

    public static bool IsReFrameworkInstalled(string? gameFolder)
    {
        if (string.IsNullOrEmpty(gameFolder)) return false;
        return File.Exists(Path.Combine(gameFolder, "dinput8.dll"))
            || File.Exists(Path.Combine(gameFolder, "REFramework.dll"));
    }

    public static string GetReFrameworkVersion(string? gameFolder)
    {
        if (string.IsNullOrEmpty(gameFolder)) return "";
        var dll = Path.Combine(gameFolder, "dinput8.dll");
        if (!File.Exists(dll)) dll = Path.Combine(gameFolder, "REFramework.dll");
        if (!File.Exists(dll)) return "";
        try { return FileVersionInfo.GetVersionInfo(dll).FileVersion?.Trim() ?? ""; }
        catch { return ""; }
    }

    public static int CountReFrameworkScripts(string? gameFolder)
    {
        if (string.IsNullOrEmpty(gameFolder)) return 0;
        var dir = Path.Combine(gameFolder, "reframework", "autorun");
        if (!Directory.Exists(dir)) return 0;
        return Directory.GetFiles(dir, "*.lua", SearchOption.AllDirectories).Length;
    }
}

