using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.REEngine.Services;
using Xunit;

namespace CatModManager.Tests.Plugins.REEngine;

/// <summary>
/// The loader gives out its patch slots in enumeration order, which is alphabetical, so the name a
/// pak is deployed under is what decides which mod wins inside the game.
/// </summary>
[Integration]
public class PakOrderRewriterTests : IDisposable
{
    private readonly string _gameFolder;

    public PakOrderRewriterTests()
    {
        _gameFolder = Path.Combine(Path.GetTempPath(), "CMM_PakOrder_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_gameFolder);
        File.WriteAllText(Path.Combine(_gameFolder, "re_chunk_000.pak"), "");
    }

    public void Dispose()
    {
        try { Directory.Delete(_gameFolder, true); } catch { }
    }

    private PakOrderRewriter Rewriter(params int[] priorities) => MountedOn(_gameFolder, priorities);

    private static PakOrderRewriter MountedOn(string gameFolder, params int[] priorities)
    {
        var rewriter = new PakOrderRewriter();
        Mount(rewriter, gameFolder, priorities);
        return rewriter;
    }

    private static void Mount(PakOrderRewriter rewriter, string gameFolder, params int[] priorities) =>
        rewriter.OnBeforeMountAsync(new MountInfo
        {
            GameFolderPath = gameFolder,
            ActiveMods     = priorities.Select(p => (IModInfo)new StubMod(p)).ToList()
        }).GetAwaiter().GetResult();

    /// <summary>
    /// Unreal ships .pak too, and a folder called pak_mods means nothing to it. Prefixing those
    /// would rename files of a game this plugin knows nothing about.
    /// </summary>
    [Fact]
    public void AnotherEnginesPakIsNotTouched()
    {
        string elsewhere = Path.Combine(_gameFolder, "NotREEngine");
        Directory.CreateDirectory(elsewhere);

        var rewriter = MountedOn(elsewhere, 1);

        Assert.Null(rewriter.Rewrite("mod.pak", new StubMod(1)));
        Assert.Null(rewriter.Rewrite(@"pak_mods\mod.pak", new StubMod(1)));
    }

    /// <summary>Higher priority sorts later, because the last patch slot is the one that wins.</summary>
    [Fact]
    public void HigherPriorityGetsTheNameThatSortsLast()
    {
        var rewriter = Rewriter(0, 1, 2);

        string low  = rewriter.Rewrite(@"pak_mods\a.pak", new StubMod(0))!;
        string high = rewriter.Rewrite(@"pak_mods\b.pak", new StubMod(2))!;

        Assert.Equal(@"pak_mods\000_a.pak", low);
        Assert.Equal(@"pak_mods\002_b.pak", high);
        Assert.True(string.CompareOrdinal(low, high) < 0);
    }

    /// <summary>
    /// Zero-padding to three digits would sort 1000 before 999, silently loading the mod list in an
    /// order the user never chose.
    /// </summary>
    [Fact]
    public void AModListTooLongForThreeDigitsWidensThePrefix()
    {
        var rewriter = Rewriter(998, 999, 1000);

        string below = rewriter.Rewrite(@"pak_mods\a.pak", new StubMod(999))!;
        string above = rewriter.Rewrite(@"pak_mods\b.pak", new StubMod(1000))!;

        Assert.True(string.CompareOrdinal(below, above) < 0, $"'{below}' must sort before '{above}'.");
    }

    /// <summary>
    /// Everything else a mod ships keeps the name its author gave it: the prefix only means
    /// something to the folder the loader enumerates.
    /// </summary>
    [Theory]
    [InlineData(@"pak_mods\readme.txt")]
    [InlineData(@"natives\stm\wp\mesh.mdf2")]
    [InlineData(@"pak_mods\nested\deep.pak")]
    [InlineData(@"natives\stm\deep.pak")]
    public void AnythingButATopLevelPakIsLeftAlone(string destination)
    {
        Assert.Null(Rewriter(1).Rewrite(destination, new StubMod(1)));
    }

    /// <summary>
    /// A mod packaged before the loader read its own folder left the pak at the game root, where
    /// the renaming was somebody else's job and where nothing reads it. It is deployed into the
    /// folder that is read, ordered like any other pak.
    /// </summary>
    [Fact]
    public void APakLeftAtTheGameRootIsDeployedWhereTheLoaderReads()
    {
        Assert.Equal(@"pak_mods\004_LadyDimitrescu.pak",
                     Rewriter(4).Rewrite("LadyDimitrescu.pak", new StubMod(4)));
    }

    /// <summary>The prefix is derived per mount, so a mod list that shrank does not keep the old width.</summary>
    [Fact]
    public void TheWidthFollowsTheMostRecentMount()
    {
        var rewriter = Rewriter(1000);
        Assert.Equal(@"pak_mods\0001_a.pak", rewriter.Rewrite(@"pak_mods\a.pak", new StubMod(1))!);

        Mount(rewriter, _gameFolder, 1);

        Assert.Equal(@"pak_mods\001_a.pak", rewriter.Rewrite(@"pak_mods\a.pak", new StubMod(1))!);
    }

    private sealed class StubMod(int priority) : IModInfo
    {
        public string Name        { get; set; } = "Mod";
        public string Version     { get; set; } = "1.0.0";
        public string Category    { get; set; } = "Uncategorized";
        public string ModRootPath => "";
        public bool   IsEnabled   => true;
        public int    Priority    => priority;
    }
}
