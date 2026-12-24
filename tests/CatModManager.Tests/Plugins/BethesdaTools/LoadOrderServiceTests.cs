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

        _service.Refresh(null, pluginsTxt, new[] { mod });

        Assert.Equal(3, _service.Entries.Count);

        Assert.Equal("AlphaMod.esm", _service.Entries[0].FileName);
        Assert.True(_service.Entries[0].IsEnabled);

        Assert.Equal("BetaMod.esm", _service.Entries[1].FileName);
        Assert.False(_service.Entries[1].IsEnabled);

        Assert.Equal("NewMod.esp", _service.Entries[2].FileName);
        Assert.True(_service.Entries[2].IsEnabled);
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

        _service.Refresh(dataDir, null, null, starfield);

        Assert.Empty(_service.Entries);
    }

    [Fact]
    public void Refresh_KeepsModPluginsThatTheVfsMountedIntoTheDataFolder()
    {
        string dataDir = GameData("Starfield.esm", "SFBGS050.esm", "CoolMod.esp");
        var mod = Mod("Cool", enabled: true, "CoolMod.esp");

        _service.Refresh(dataDir, null, new[] { mod });

        Assert.Single(_service.Entries);
        Assert.Equal("CoolMod.esp", _service.Entries[0].FileName);
    }

    [Fact]
    public void Refresh_StillDropsKnownMastersWhenTheDataFolderIsUnreadable()
    {
        var starfield = new BethesdaGame("Starfield", UsesStarFormat: true,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Starfield.esm" });
        var mod = Mod("Weird", enabled: true, "Starfield.esm", "CoolMod.esp");

        _service.Refresh(null, null, new[] { mod }, starfield);

        Assert.Single(_service.Entries);
        Assert.Equal("CoolMod.esp", _service.Entries[0].FileName);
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

        _service.Refresh(null, pluginsTxt, new[] { mod });

        Assert.Equal(["Old.esm", "BrandNew.esm", "ExistingMod.esp"],
                     _service.Entries.Select(e => e.FileName));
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

        _service.Refresh(null, pluginsTxt, new[] { mod });

        Assert.Equal(["Disabled.esp", "Regular.esp", "Master.esm", "Another.esp"],
                     _service.Entries.Select(e => e.FileName));
        Assert.False(_service.Entries[0].IsEnabled);
    }

    [Fact]
    public void Refresh_FindsPluginsNestedUnderModDataFolder()
    {
        var mod = ModWithSubfolder("Nested", "Data", "Nested.esp");

        _service.Refresh(null, null, new[] { mod });

        Assert.Single(_service.Entries);
        Assert.Equal("Nested.esp", _service.Entries[0].FileName);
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

        _service.Refresh(null, null, new[] { mod1 });

        Assert.Single(_service.Entries);
        Assert.Equal("Mod1Plugin.esp", _service.Entries[0].FileName);
    }

    [Fact]
    public void Refresh_ReadsEveryLineOfAnUnstarredFileAsEnabled()
    {
        string pluginsTxt = Path.Combine("AppData", "plugins.txt");
        _fileService.FileExists(pluginsTxt).Returns(true);
        _fileService.ReadAllLines(pluginsTxt).Returns(new[] { "A.esp" });
        var mod = Mod("Pack", enabled: true, "A.esp");

        _service.Refresh(null, pluginsTxt, new[] { mod }, new BethesdaGame("Oblivion", UsesStarFormat: false));

        Assert.True(Assert.Single(_service.Entries).IsEnabled);
    }

    [Fact]
    public void Save_WritesCorrectFormat_Star()
    {
        string pluginsTxt = "C:\\AppData\\plugins.txt";
        _service.Entries.Add(new EspEntry("A.esp", true, 0));
        _service.Entries.Add(new EspEntry("B.esp", false, 1));

        _service.Save(pluginsTxt, true);

        _fileService.Received().WriteAllLines(pluginsTxt, Arg.Is<string[]>(lines => 
            lines[0] == "*A.esp" && lines[1] == "B.esp"));
    }

    [Fact]
    public void Save_OmitsDisabledEntries_NoStar()
    {
        string pluginsTxt = "C:\\AppData\\plugins.txt";
        _service.Entries.Add(new EspEntry("A.esp", true, 0));
        _service.Entries.Add(new EspEntry("B.esp", false, 1));
        _service.Entries.Add(new EspEntry("C.esp", true, 2));

        _service.Save(pluginsTxt, false);

        _fileService.Received().WriteAllLines(pluginsTxt, Arg.Is<string[]>(lines =>
            lines.Length == 2 && lines[0] == "A.esp" && lines[1] == "C.esp"));
    }

    [Fact]
    public void RecalculateOrder_UpdatesIndices()
    {
        var e1 = new EspEntry("A.esp", true, 99);
        var e2 = new EspEntry("B.esp", true, 99);
        _service.Entries.Add(e1);
        _service.Entries.Add(e2);

        _service.RecalculateOrder();

        Assert.Equal(0, e1.LoadOrder);
        Assert.Equal(1, e2.LoadOrder);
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

        _service.Refresh(gameData, null, new[] { mod });

        Assert.Contains(_service.Entries, e => e.FileName == "Folkvangr.esp");
        Assert.DoesNotContain(_service.Entries, e => e.FileName == "Skyrim.esm");
    }
}
