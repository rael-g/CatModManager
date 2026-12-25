using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Core.Services;

[Integration]
public sealed class LeftoverCopyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CMM_Leftover_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void ALeftoverInAModIsNeitherDeployedNorCountedInAConflict()
    {
        var mod = Path.Combine(_root, "mod");
        Write(Path.Combine(mod, "kept.bin"));
        Write(PartialCopy.Beside(Path.Combine(mod, "a.bin")));
        Write(Path.Combine(PartialCopy.Beside(Path.Combine(mod, "saves")), "one.sav"));
        var mods = new List<Mod> { new("mod", mod, 0) { IsEnabled = true }, new("same", mod, 1) { IsEnabled = true } };
        var resolver = new SimpleConflictResolver(new MockLogService());

        var deployed = resolver.ResolveConflicts(mods, Path.Combine(_root, "game"));
        var disputed = resolver.GetConflictReport(mods).SelectMany(r => r.Conflicts).Select(c => c.FilePath);

        Assert.Equal(["kept.bin"], deployed.Keys);
        Assert.Equal(["kept.bin", "kept.bin"], disputed);
    }

    [Fact]
    public void ALeftoverInTheGameIsReportedHoweverOldItIs()
    {
        var game = Path.Combine(_root, "game");
        Write(Path.Combine(game, "vanilla.esm"));
        var leftover = PartialCopy.Beside(Path.Combine(game, "a.bin"));
        Write(leftover);

        var before = MountScan.Names(game, []);
        var appeared = MountScan.Since(game, DateTime.UtcNow.AddHours(1), new HashSet<string>(
            before.Select(name => Path.Combine(game, name))));

        Assert.Equal(["vanilla.esm"], before);
        Assert.Equal([Path.GetFileName(leftover)], appeared.Select(f => f.RelPath));
    }

    private static void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "half");
    }
}
