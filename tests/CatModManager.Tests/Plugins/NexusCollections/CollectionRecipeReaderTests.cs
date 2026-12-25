using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CmmPlugin.BethesdaTools.Services;
using CmmPlugin.NexusCollections;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusCollections;

[Integration]
public sealed class CollectionRecipeReaderTests : IDisposable
{
    private const string Md5 = "9460370bb0ca1c98a779b1bcc6861c2c";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-collection-" + Path.GetRandomFileName());
    private readonly string _folder;
    private readonly string _work;
    private readonly List<string> _log = [];
    private readonly UiExtensionHost _host = new();

    public CollectionRecipeReaderTests()
    {
        _folder = Directory.CreateDirectory(Path.Combine(_root, "collection")).FullName;
        _work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;

        var context = Substitute.For<IPluginContext>();
        context.Ui.Returns(_host);
        context.Log.When(l => l.Log(Arg.Any<string>())).Do(c => _log.Add(c.Arg<string>()));
        new NexusCollectionsPlugin().Initialize(context);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private void Put(string path, string text)
    {
        var full = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private RecipeReading? Read() =>
        RecipeReaders.Read(_host.RecipeReaders, _folder, _work, new RecipeLimits(long.MaxValue));

    [Fact]
    public void AManifestWithEveryRowOfTheTableBecomesARecipe()
    {
        Put("collection.json", $$"""
        {
          "info": { "name": "c", "domainName": "skyrimspecialedition", "gameVersions": ["1"],
                    "installInstructions": "Start a **new** game." },
          "collectionConfig": { "a": 1 },
          "tools": [ { "name": "t" } ],
          "mods": [
            { "name": "nexus", "version": "2.0", "optional": true, "phase": 3, "domainName": "Skyrim",
              "instructions": "Read me.",
              "source": { "type": "nexus", "modId": 10, "fileId": 20, "md5": "{{Md5}}", "fileSize": 5,
                          "fileExpression": "n.7z", "tag": "t1" },
              "hashes": [ { "path": "textures\\a.dds", "md5": "{{Md5}}" } ],
              "choices": { "type": "fomod", "options": [ { "name": "S", "groups": [
                { "name": "G", "choices": [ { "name": "O", "idx": 1 } ] } ] } ] },
              "patches": { "a.esp": "ff" }, "fileOverrides": [ "x" ], "details": { "type": "dinput", "category": "c" } },
            { "name": "bundled", "source": { "type": "bundle", "fileExpression": "My Mod" },
              "hashes": [ { "path": "ignored" } ] },
            { "name": "direct", "source": { "type": "direct", "url": "https://example.invalid/f.zip", "md5": "{{Md5}}" } },
            { "name": "browse", "source": { "type": "browse", "url": "https://example.invalid/p",
              "instructions": "Take the blue one.", "logicalFilename": "Blue" } },
            { "name": "manual", "source": { "type": "manual", "instructions": "Ask the author.", "fileExpression": "m.zip" },
              "hashes": [ { "path": "a", "md5": "{{Md5}}" }, { "path": "b" } ] }
          ],
          "modRules": [
            { "type": "after", "source": { "tag": "t1" }, "reference": { "logicalFileName": "Blue" } },
            { "type": "before", "source": { "fileMD5": "{{Md5}}", "repo": { "fileId": "20" } },
              "reference": { "fileExpression": "m.zip" } },
            { "type": "conflicts", "source": { "repo": { "fileId": "20" } }, "reference": { "fileExpression": "m.zip" } },
            { "type": "requires", "source": { "tag": "t1" }, "reference": { "tag": "nobody" } },
            { "type": "before", "source": { "tag": "nobody" }, "reference": { "tag": "t1" } }
          ],
          "plugins": [ { "name": "B.esp" }, { "name": "A.esm", "enabled": false } ],
          "pluginRules": { "plugins": [ { "name": "B.esp" } ], "groups": [] }
        }
        """);
        Put("Bundled/My Mod/b.esp", "b");
        Put("Bundled/My Mod/textures/a.dds", "a");
        Put("ini tweaks/x.ini", "[a]");

        var reading = Read()!;

        Assert.Equal(new RecipeGame(null, "", "skyrimspecialedition"), reading.Recipe.Game);
        Assert.Equal("Start a **new** game.", reading.Recipe.Instructions);
        var mods = reading.Recipe.Mods.Reverse().ToList();
        Assert.Equal(["bundled", "direct", "browse", "nexus", "manual"], mods.Select(m => m.Name));
        var packages = mods.ToDictionary(m => m.Name, m => Assert.Single(m.Packages));

        var nexus = packages["nexus"];
        Assert.Equal(new ModOrigin("nexus", "skyrim/mods/10/files/20"), nexus.Origin);
        Assert.Equal(new RecipePackageFile("n.7z", 5, Md5: Md5), nexus.File);
        Assert.Equal([new RecipeContentFile("textures\\a.dds", Md5)], nexus.Contents);
        Assert.Equal(new FomodPresetOption(1, "O"),
                     FomodPreset.Parse(nexus.Choices!.Data)!.Steps[0].Groups[0].Options[0]);
        Assert.Equal((true, "2.0", "Read me."), (mods[3].Optional, mods[3].Version, mods[3].Instructions));

        var bundled = packages["bundled"];
        var attached = Assert.Single(reading.Files);
        Assert.Equal(attached.Entry, bundled.LocalFile);
        Assert.Equal("My Mod.zip", bundled.File!.Name);
        Assert.Null(bundled.Contents);
        Assert.Equal([new FileMove("b.esp", "b.esp"), new FileMove("textures\\a.dds", "textures\\a.dds")],
                     bundled.Result);
        using (var zip = ZipFile.OpenRead(attached.Path))
            Assert.Equal(["b.esp", "textures/a.dds"], zip.Entries.Select(e => e.FullName));

        Assert.Equal(new RecipePage("https://example.invalid/f.zip", ""), packages["direct"].Page);
        Assert.Null(packages["direct"].Origin);
        Assert.Equal(Md5, packages["direct"].File!.Md5);
        Assert.Equal(new RecipePage("https://example.invalid/p", "Take the blue one."), packages["browse"].Page);
        Assert.Equal(new RecipePage(null, "Ask the author."), packages["manual"].Page);
        Assert.Null(packages["manual"].Contents);

        Assert.Equal(
            ["LOOT rules", "INI tweaks", "Tools", "Binary patches", "File overrides", "Mod types", "Conflict rules",
             "The collection's 'collectionConfig.a'"],
            reading.Recipe.NotApplied.Select(n => n.What));
        Assert.Equal(["nexus", "manual"], reading.Recipe.NotApplied.Single(n => n.What == "Conflict rules").Mods);
        Assert.Contains(_log, line => line.Contains("'before' rule"));

        var order = reading.Recipe.PluginData["CmmPlugin.BethesdaTools"]["order"];
        Assert.Equal([new PluginState("B.esp", true), new PluginState("A.esm", false)],
                     JsonSerializer.Deserialize<PluginOrders.StoredOrder>(order)!.Plugins);
    }

    [Fact]
    public void AManifestWithACircleOfRulesKeepsItsOrderThereAndSaysSo()
    {
        Put("collection.json", """
        { "info": { "domainName": "skyrim" },
          "mods": [ { "name": "a", "source": { "tag": "a" } }, { "name": "b", "source": { "tag": "b" } },
                    { "name": "c", "source": { "tag": "c" } } ],
          "modRules": [ { "type": "before", "source": { "tag": "c" }, "reference": { "tag": "b" } },
                        { "type": "before", "source": { "tag": "b" }, "reference": { "tag": "c" } } ] }
        """);

        var reading = Read()!;

        Assert.Equal(["c", "b", "a"], reading.Recipe.Mods.Select(m => m.Name));
        Assert.Contains(_log, line => line.EndsWith("b, c"));
    }

    [Fact]
    public void AFieldOfARuleThatMatchesSeveralModsLeavesItToTheNext()
    {
        Put("collection.json", """
        { "info": { "domainName": "skyrim" },
          "mods": [ { "name": "a", "source": { "tag": "x", "logicalFilename": "A" } },
                    { "name": "b", "source": { "tag": "x", "logicalFilename": "B" } } ],
          "modRules": [ { "type": "after", "source": { "tag": "x", "logicalFileName": "A" },
                          "reference": { "tag": "x", "logicalFileName": "B" } } ] }
        """);

        Assert.Equal(["a", "b"], Read()!.Recipe.Mods.Select(m => m.Name));
    }

    [Fact]
    public void AnUnknownPartThatHoldsNothingIsNotListed()
    {
        Put("collection.json", """
        { "info": { "domainName": "skyrim" }, "mods": [ {} ],
          "a": null, "b": {}, "c": [], "d": "", "e": 0, "f": false }
        """);

        Assert.Equal(["The collection's 'e'", "The collection's 'f'"],
                     Read()!.Recipe.NotApplied.Select(n => n.What));
    }

    [Fact]
    public void TheRecommendationOfANewProfileIsMetAndTheRestOfTheConfigurationIsListed()
    {
        Put("collection.json", """
        { "info": { "domainName": "skyrim" }, "mods": [ {} ],
          "collectionConfig": { "recommendNewProfile": true, "other": 1, "empty": [] } }
        """);

        Assert.Equal(["The collection's 'collectionConfig.other'"],
                     Read()!.Recipe.NotApplied.Select(n => n.What));
    }

    [Fact]
    public void AFieldOfAnotherTypeCountsAsAbsentAndIsLogged()
    {
        Put("collection.json", """
        { "info": { "domainName": "skyrim" }, "modRules": 3, "plugins": "x",
          "mods": [ 7, { "name": 5, "optional": "yes", "choices": [], "hashes": {},
                         "source": { "type": "nexus", "modId": "1", "fileId": 2.5 } } ] }
        """);

        var mod = Assert.Single(Read()!.Recipe.Mods);

        Assert.Equal("Mod 1", mod.Name);
        Assert.False(mod.Optional);
        Assert.Null(mod.Packages[0].Origin);
        foreach (var field in new[] { "mods", "name", "optional", "choices", "hashes", "modId", "fileId", "modRules", "plugins" })
            Assert.Contains(_log, line => line.Contains($"'{field}'"));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../outside")]
    [InlineData("link")]
    [InlineData("absent")]
    public void ABundledFolderOutsideBundledIsNotPacked(string name)
    {
        Put("outside/secret", "s");
        Put("bundled/inside/a", "a");
        Directory.CreateSymbolicLink(Path.Combine(_folder, "bundled", "link"), Path.Combine(_folder, "outside"));
        File.CreateSymbolicLink(Path.Combine(_folder, "bundled", "inside", "s"), Path.Combine(_folder, "outside", "secret"));
        Put("collection.json", $$"""
        { "info": { "domainName": "skyrim" },
          "mods": [ { "name": "good", "source": { "type": "bundle", "fileExpression": "inside" } },
                    { "name": "bad", "source": { "type": "bundle", "fileExpression": "{{name}}" } } ] }
        """);

        var reading = Read()!;

        var packages = reading.Recipe.Mods.ToDictionary(m => m.Name, m => m.Packages[0]);
        Assert.Null(packages["bad"].LocalFile);
        Assert.Equal([new FileMove("a", "a")], packages["good"].Result);
        Assert.Single(reading.Files);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{ \"mods\": 1 }")]
    [InlineData("not json")]
    [InlineData("{ \"mods\": [ {} ] }")]
    [InlineData("{ \"info\": 1, \"mods\": [ {} ] }")]
    [InlineData("{ \"info\": {}, \"mods\": [ {} ] }")]
    [InlineData("{ \"info\": { \"domainName\": \" \" }, \"mods\": [ {} ] }")]
    public void WhatIsNotACollectionIsLeftToOthers(string json)
    {
        Put("collection.json", json);

        Assert.Null(Read());
    }

    [Fact]
    public void ACollectionWithoutModsIsRefused()
    {
        Put("collection.json", """{ "info": { "domainName": "skyrim" }, "mods": [ 1 ] }""");

        Assert.Contains("no mod", Assert.Throws<RecipeException>(Read).Message);
    }
}
