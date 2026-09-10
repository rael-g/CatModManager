using CatModManager.Tests.Support;
using System;
using System.IO;
using Xunit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Which mod a file belongs to, and at what priority — the answer that decides who wins when two
/// mount points claim the same destination.
/// </summary>
[Integration]
public class ModPriorityIndexTests : IDisposable
{
    private readonly string _root;

    public ModPriorityIndexTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "PriorityIndex_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public void AFileInsideAModFolderCarriesThatModsPriority()
    {
        var index = IndexOf(new Mod("A", At("mods", "A"), 7));

        Assert.Equal(7, index.Of(Source(At("mods", "A"), "a.esp")));
    }

    [Fact]
    public void AFileNoModClaimsRanksBelowEveryMod()
    {
        var index = IndexOf(new Mod("A", At("mods", "A"), 7));

        int priority = index.Of(Source(At("game"), "vanilla.esm"));

        Assert.Equal(int.MinValue, priority);
        Assert.True(priority < 7);
    }

    [Fact]
    public void ADeeplyNestedFileStillFindsItsMod()
    {
        var index = IndexOf(new Mod("A", At("mods", "A"), 3));

        Assert.Equal(3, index.Of(Source(At("mods", "A", "textures", "actors"), "skin.dds")));
    }

    /// <summary>
    /// With one mod root nested inside another, the highest priority among the matches wins — not
    /// whichever root happens to sit closest to the file.
    /// </summary>
    [Fact]
    public void NestedModFoldersResolveToTheHighestPriorityAmongThem()
    {
        string outer = At("nest");
        string inner = At("nest", "Inner");
        var file = Source(inner, "f.txt");

        Assert.Equal(9, IndexOf(new Mod("Outer", outer, 9), new Mod("Inner", inner, 2)).Of(file));
        Assert.Equal(9, IndexOf(new Mod("Outer", outer, 2), new Mod("Inner", inner, 9)).Of(file));
    }

    [Fact]
    public void AModWithNoFolderIsIgnoredRatherThanMatchingEverything()
    {
        var index = IndexOf(new Mod("Ghost", "", 99));

        Assert.Equal(int.MinValue, index.Of(Source(At("game"), "vanilla.esm")));
    }

    private static VfsOrchestrationService.ModPriorityIndex IndexOf(params Mod[] mods) => new(mods);

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    private static PhysicalFileSource Source(string dir, string name)
    {
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, "x");
        return new PhysicalFileSource(path);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
