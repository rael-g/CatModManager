using CatModManager.Tests.Support;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// The mod and download folders default to living inside the game folder, which puts them in the
/// path of the base folder scan.
/// </summary>
[Integration]
public class MountSkipsWorkingFoldersTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ILogService _log = new LogService("");
    private readonly IArchiveExtractor _extractor = new SharpCompressArchiveExtractor();

    public MountSkipsWorkingFoldersTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "WorkingFolders_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void TheModFolderInsideTheGameFolderIsNotScannedAsAGameFile()
    {
        string gameFolder = Path.Combine(_tempDir, "Game");
        string modsFolder = Path.Combine(gameFolder, "cmm", "mods");
        string modDir = Path.Combine(modsFolder, "SomeMod");
        Directory.CreateDirectory(modDir);

        File.WriteAllText(Path.Combine(gameFolder, "game.exe"), "game");
        File.WriteAllText(Path.Combine(modDir, "mod.esp"), "mod");

        var resolver = new SimpleConflictResolver(_log, _extractor);
        var map = resolver.ResolveConflicts(new List<Mod>(), gameFolder, null, [modsFolder]);

        Assert.True(map.ContainsKey("game.exe"));
        Assert.DoesNotContain(map.Keys, k => k.Contains("mod.esp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AnExcludedFolderDoesNotStopTheRestOfTheScan()
    {
        string gameFolder = Path.Combine(_tempDir, "Game2");
        string downloads = Path.Combine(gameFolder, "cmm", "downloads");
        Directory.CreateDirectory(downloads);
        Directory.CreateDirectory(Path.Combine(gameFolder, "Data"));

        File.WriteAllText(Path.Combine(downloads, "big.7z"), "archive");
        File.WriteAllText(Path.Combine(gameFolder, "Data", "vanilla.bsa"), "bsa");

        var resolver = new SimpleConflictResolver(_log, _extractor);
        var map = resolver.ResolveConflicts(new List<Mod>(), gameFolder, null, [downloads]);

        Assert.True(map.ContainsKey(@"Data\vanilla.bsa"));
        Assert.DoesNotContain(map.Keys, k => k.Contains("big.7z", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A mod is still deployed normally when it happens to live under an excluded folder — the
    /// exclusion applies to the base scan only, never to the mod overlay.
    /// </summary>
    [Fact]
    public void ExcludingTheModFolderDoesNotStopTheModsThemselvesFromBeingMapped()
    {
        string gameFolder = Path.Combine(_tempDir, "Game3");
        string modsFolder = Path.Combine(gameFolder, "cmm", "mods");
        string modDir = Path.Combine(modsFolder, "SomeMod");
        Directory.CreateDirectory(modDir);
        Directory.CreateDirectory(gameFolder);

        File.WriteAllText(Path.Combine(modDir, "textures.dds"), "mod");

        var resolver = new SimpleConflictResolver(_log, _extractor);
        var mods = new List<Mod> { new Mod("SomeMod", modDir, 1) };
        var map = resolver.ResolveConflicts(mods, gameFolder, null, [modsFolder]);

        Assert.True(map.ContainsKey("textures.dds"));
        Assert.Contains("SomeMod", ((PhysicalFileSource)map["textures.dds"]).FilePath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }
}
