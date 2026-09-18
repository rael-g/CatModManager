using CatModManager.Tests.Support;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Vfs;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Mount points resolve their mods independently, so nothing inside one of them can see how the
/// other spells a shared directory. These pin the pass that reconciles them.
/// </summary>
[Integration]
public class MountPointCaseTests : IDisposable
{
    private readonly string _gameFolder;

    public MountPointCaseTests()
    {
        _gameFolder = Path.Combine(Path.GetTempPath(), "CMM_MpCase_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_gameFolder);
    }

    /// <summary>
    /// The case that was reported: a mod packaged the Vortex way carries its own "Data/textures"
    /// and is mounted at the game root, while an ordinary mod is mounted into Data and writes
    /// "Textures". Both land in the game's Data folder, and on a case-sensitive filesystem the game
    /// then reads only one of the two directories.
    /// </summary>
    [Fact]
    public void TwoMountPointsSpellingADirectoryDifferentlyStillShareOneDirectory()
    {
        var planned = new[]
        {
            Plan("Game Root", "",     @"Data\textures\lamp.dds"),
            Plan("Data",      "Data", @"Textures\Clutter\wall.dds"),
        }.ToList();

        VfsOrchestrationService.SettleCase(planned, _gameFolder);

        Assert.Single(DeployedDirectories(planned), d => d.Equals("textures", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A directory the game already ships decides its own spelling; no mod renames it.</summary>
    [Fact]
    public void ADirectoryAlreadyOnDiskKeepsItsSpelling()
    {
        Directory.CreateDirectory(Path.Combine(_gameFolder, "Data", "Scripts"));

        var planned = new[] { Plan("Data", "Data", @"scripts\quest.pex") }.ToList();

        VfsOrchestrationService.SettleCase(planned, _gameFolder);

        Assert.Equal(@"Scripts\quest.pex", Assert.Single(planned[0].Map.Keys));
    }

    /// <summary>Every key stays: settling case must not lose a file, only respell where it goes.</summary>
    [Fact]
    public void NoFileIsLostWhileSettling()
    {
        var planned = new[]
        {
            Plan("Game Root", "",     @"Data\textures\a.dds", @"Data\textures\b.dds"),
            Plan("Data",      "Data", @"Textures\c.dds"),
        }.ToList();

        VfsOrchestrationService.SettleCase(planned, _gameFolder);

        Assert.Equal(3, planned.Sum(p => p.Map.Count));
    }

    /// <summary>Where each file ends up on disk, relative to the game folder.</summary>
    private IEnumerable<string> DeployedDirectories(
        List<VfsOrchestrationService.PlannedMount> planned) =>
        planned.SelectMany(p => p.Map.Keys.Select(k =>
                   Path.GetRelativePath(_gameFolder, Path.Combine(p.Target, k.Replace('\\', Path.DirectorySeparatorChar)))))
               .Select(rel => rel.Split(Path.DirectorySeparatorChar)[1])
               .Distinct(StringComparer.Ordinal);

    private VfsOrchestrationService.PlannedMount Plan(
        string name, string path, params string[] keys)
    {
        var map = new Dictionary<string, IFileSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
            map[key] = new Nothing();

        return new VfsOrchestrationService.PlannedMount(
            new MountPointDef(name.ToLowerInvariant(), name, path),
            MountPointDef.Resolve(path, _gameFolder),
            null!, map, 1, new Dictionary<string, Mod>());
    }

    /// <summary>Only the keys of the map are read here, so the sources need not be anything.</summary>
    private sealed class Nothing : IFileSource
    {
        public long Length => 0;
        public DateTime LastWriteTime => DateTime.UnixEpoch;
        public Stream OpenRead() => Stream.Null;
    }

    public void Dispose()
    {
        try { Directory.Delete(_gameFolder, true); } catch { }
    }
}
