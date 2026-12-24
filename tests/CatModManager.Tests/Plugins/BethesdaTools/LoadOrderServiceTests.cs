using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using NSubstitute;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Services;
using CmmPlugin.BethesdaTools.Models;

namespace CatModManager.Tests.Plugins.BethesdaTools;

public class LoadOrderServiceTests
{
    private readonly IPluginLogger _log = Substitute.For<IPluginLogger>();
    private readonly IFileService _fileService = Substitute.For<IFileService>();
    private readonly LoadOrderService _service;

    public LoadOrderServiceTests()
    {
        _service = new LoadOrderService(_log, _fileService);
    }

    /// <summary>A managed mod whose root folder ships the given plugin files.</summary>
    private IModInfo Mod(string name, bool enabled, params string[] plugins)
    {
        string root = Path.Combine("Mods", name);
        var mod = Substitute.For<IModInfo>();
        mod.ModRootPath.Returns(root);
        mod.IsEnabled.Returns(enabled);
        _fileService.DirectoryExists(root).Returns(true);
        _fileService.GetFiles(root, "*").Returns(plugins.Select(p => Path.Combine(root, p)).ToArray());
        return mod;
    }

    /// <summary>The game's own Data folder, holding only files the engine ships.</summary>
    private string GameData(params string[] plugins)
    {
        string dir = Path.Combine("Game", "Data");
        _fileService.DirectoryExists(dir).Returns(true);
        _fileService.GetFiles(dir, "*").Returns(plugins.Select(p => Path.Combine(dir, p)).ToArray());
        return dir;
    }

    private List<PluginState> Entries { get; set; } = [];

    /// <summary>What the tab shows for a profile that takes the order of the file.</summary>
    private void Refresh(string? dataFolderPath, string? pluginsTextPath, IEnumerable<IModInfo>? mods,
                         BethesdaGame? game = null)
    {
        var installed = _service.Installed(dataFolderPath, mods, game);
        var order = pluginsTextPath == null ? [] : _service.Read(pluginsTextPath, game?.UsesStarFormat ?? true)!;
        Entries = PluginOrder.Merge(order, installed).Where(p => installed.Contains(p.Name)).ToList();
    }

    [Fact]
    public void Refresh_MergesDiscoveredAndOrderedPlugins()
    {
        string pluginsTxt = Path.Combine("AppData", "plugins.txt");
        _fileService.FileExists(pluginsTxt).Returns(true);

        var mod = Mod("Pack", enabled: true, "AlphaMod.esm", "BetaMod.esm", "NewMod.esp");

        _fileService.ReadAllLines(pluginsTxt).Returns(new[] {
            "*AlphaMod.esm",
            "BetaMod.esm"
        });

        Refresh(null, pluginsTxt, new[] { mod });

        Assert.Equal(3, Entries.Count);

        Assert.Equal("AlphaMod.esm", Entries[0].Name);
        Assert.True(Entries[0].Enabled);

        Assert.Equal("BetaMod.esm", Entries[1].Name);
        Assert.False(Entries[1].Enabled);

        Assert.Equal("NewMod.esp", Entries[2].Name);
        Assert.True(Entries[2].Enabled);
    }

    [Fact]
    public void Refresh_TreatsEveryPluginShippedWithTheGameAsOwnedByTheEngine()
    {
        string dataDir = GameData(
            "Starfield.esm", "Constellation.esm", "OldMars.esm", "BlueprintShips-Starfield.esm",
            "BlueprintShips-SFBGS050.esm", "SFBGS00D.esm", "SFBGS047.esm", "SFBGS050.esm");

        var starfield = new BethesdaGame("Starfield", UsesStarFormat: true,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Starfield.esm", "Constellation.esm" });   // deliberately stale

        Refresh(dataDir, null, null, starfield);

        Assert.Empty(Entries);
    }

    [Fact]
    public void Refresh_KeepsModPluginsThatTheVfsMountedIntoTheDataFolder()
    {
        string dataDir = GameData("Starfield.esm", "SFBGS050.esm", "CoolMod.esp");
        var mod = Mod("Cool", enabled: true, "CoolMod.esp");

        Refresh(dataDir, null, new[] { mod });

        Assert.Single(Entries);
        Assert.Equal("CoolMod.esp", Entries[0].Name);
    }

    [Fact]
    public void Refresh_StillDropsKnownMastersWhenTheDataFolderIsUnreadable()
    {
        var starfield = new BethesdaGame("Starfield", UsesStarFormat: true,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Starfield.esm" });
        var mod = Mod("Weird", enabled: true, "Starfield.esm", "CoolMod.esp");

        Refresh(null, null, new[] { mod }, starfield);

        Assert.Single(Entries);
        Assert.Equal("CoolMod.esp", Entries[0].Name);
    }

    /// <summary>
    /// A master nobody has placed yet cannot go at the end — the engine rejects a master below a
    /// regular plugin.
    /// </summary>
    [Fact]
    public void Refresh_PutsANewMasterAfterTheMastersAlreadyThere()
    {
        string pluginsTxt = Path.Combine("AppData", "plugins.txt");
        _fileService.FileExists(pluginsTxt).Returns(true);
        _fileService.ReadAllLines(pluginsTxt).Returns(new[] { "*Old.esm", "*ExistingMod.esp" });

        var mod = Mod("Pack", enabled: true, "Old.esm", "ExistingMod.esp", "BrandNew.esm");

        Refresh(null, pluginsTxt, new[] { mod });

        Assert.Equal(["Old.esm", "BrandNew.esm", "ExistingMod.esp"],
                     Entries.Select(e => e.Name));
    }

    /// <summary>
    /// The order on disk is somebody's answer — LOOT's, or the user's, dragging rows. A refresh
    /// reads it; it does not improve on it.
    /// </summary>
    [Fact]
    public void Refresh_LeavesAnOrderItDidNotWriteExactlyAsItFoundIt()
    {
        string pluginsTxt = Path.Combine("AppData", "plugins.txt");
        _fileService.FileExists(pluginsTxt).Returns(true);
        _fileService.ReadAllLines(pluginsTxt).Returns(
            new[] { "Disabled.esp", "*Regular.esp", "*Master.esm", "*Another.esp" });

        var mod = Mod("Pack", enabled: true, "Disabled.esp", "Regular.esp", "Master.esm", "Another.esp");

        Refresh(null, pluginsTxt, new[] { mod });

        Assert.Equal(["Disabled.esp", "Regular.esp", "Master.esm", "Another.esp"],
                     Entries.Select(e => e.Name));
        Assert.False(Entries[0].Enabled);
    }

    [Fact]
    public void Refresh_FindsPluginsNestedUnderModDataFolder()
    {
        var mod = ModWithSubfolder("Nested", "Data", "Nested.esp");

        Refresh(null, null, new[] { mod });

        Assert.Single(Entries);
        Assert.Equal("Nested.esp", Entries[0].Name);
    }

    [Fact]
    public void Refresh_HandlesActiveMods()
    {
        var mod1 = Substitute.For<IModInfo>();
        string modRoot = Path.Combine("Mods", "Mod1");
        mod1.IsEnabled.Returns(true);
        mod1.ModRootPath.Returns(modRoot);

        _fileService.DirectoryExists(modRoot).Returns(true);
        _fileService.GetFiles(modRoot, "*").Returns(new[] { Path.Combine(modRoot, "Mod1Plugin.esp") });

        Refresh(null, null, new[] { mod1 });

        Assert.Single(Entries);
        Assert.Equal("Mod1Plugin.esp", Entries[0].Name);
    }

    [Fact]
    public void Refresh_ReadsEveryLineOfAnUnstarredFileAsEnabled()
    {
        string pluginsTxt = Path.Combine("AppData", "plugins.txt");
        _fileService.FileExists(pluginsTxt).Returns(true);
        _fileService.ReadAllLines(pluginsTxt).Returns(new[] { "A.esp" });
        var mod = Mod("Pack", enabled: true, "A.esp");

        Refresh(null, pluginsTxt, new[] { mod }, new BethesdaGame("Oblivion", UsesStarFormat: false));

        Assert.True(Assert.Single(Entries).Enabled);
    }

    [Fact]
    public void Write_MarksTheEnabledOnesInTheStarFormat()
    {
        _service.Write("plugins.txt", [new("A.esp", true), new("B.esp", false)], true);

        _fileService.Received().WriteAllLines("plugins.txt", Arg.Is<string[]>(lines =>
            lines[0] == "*A.esp" && lines[1] == "B.esp"));
    }

    [Fact]
    public void Write_OmitsDisabledEntries_NoStar()
    {
        _service.Write("plugins.txt", [new("A.esp", true), new("B.esp", false), new("C.esp", true)], false);

        _fileService.Received().WriteAllLines("plugins.txt", Arg.Is<string[]>(lines =>
            lines.Length == 2 && lines[0] == "A.esp" && lines[1] == "C.esp"));
    }

    /// <summary>A managed mod that ships its plugin one level down, in a subfolder of the given name.</summary>
    private IModInfo ModWithSubfolder(string name, string subfolder, string plugin)
    {
        string root = Path.Combine("Mods", name);
        string sub  = Path.Combine(root, subfolder);

        var mod = Substitute.For<IModInfo>();
        mod.ModRootPath.Returns(root);
        mod.IsEnabled.Returns(true);

        _fileService.DirectoryExists(root).Returns(true);
        _fileService.GetFiles(root, "*").Returns(Array.Empty<string>());
        _fileService.GetDirectories(root).Returns(new[] { sub });
        _fileService.DirectoryExists(sub).Returns(true);
        _fileService.GetFiles(sub, "*").Returns(new[] { Path.Combine(sub, plugin) });
        return mod;
    }

    /// <summary>
    /// A mod whose plugin sits under a lowercase "data" folder is still the mod's plugin.
    ///
    /// The subfolder name is matched case-insensitively even on a case-sensitive filesystem, where
    /// joining the literal "Data" finds nothing. Getting this wrong does more than hide one row:
    /// with the mod mounted the plugin is sitting in the game's Data folder, and a plugin no
    /// managed mod appears to provide is taken for one the engine owns and filtered out on purpose.
    /// </summary>
    [Theory]
    [InlineData("Data")]
    [InlineData("data")]
    public void APluginUnderTheModsOwnDataFolderIsNotMistakenForTheGamesOwn(string subfolder)
    {
        var mod = ModWithSubfolder("Folkvangr", subfolder, "Folkvangr.esp");

        string gameData = GameData("Skyrim.esm", "Folkvangr.esp");

        Refresh(gameData, null, new[] { mod });

        Assert.Contains(Entries, e => e.Name == "Folkvangr.esp");
        Assert.DoesNotContain(Entries, e => e.Name == "Skyrim.esm");
    }
}
