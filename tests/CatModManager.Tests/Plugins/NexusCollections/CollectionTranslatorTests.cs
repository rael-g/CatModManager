using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Services;
using CmmPlugin.NexusCollections;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusCollections;

public sealed class CollectionTranslatorTests
{
    private static readonly RecipeGame Game = new("skyrim", "SkyrimSE.exe");
    private readonly List<string> _log = [];

    private static CollectionMod Mod(string name, CollectionSource? source = null) =>
        new(name, "1", source ?? new CollectionSource.NexusFile("", 1, 2));

    private TranslatedCollection Translate(CollectionManifest manifest) =>
        CollectionTranslator.Translate(manifest, Game, _log.Add);

    /// <summary>The mods as they are installed: the list shows the last one first.</summary>
    private IEnumerable<string> Installed(params CollectionRule[] rules) =>
        Translate(new CollectionManifest { Mods = [Mod("a"), Mod("b"), Mod("c"), Mod("d")], Rules = rules })
            .Recipe.Mods.Select(m => m.Name).Reverse();

    [Fact]
    public void WithoutRulesTheManifestOrderStands() => Assert.Equal(["a", "b", "c", "d"], Installed());

    [Fact]
    public void RulesMoveOnlyWhatTheyName()
    {
        Assert.Equal(["b", "a", "c", "d"], Installed(new CollectionRule(0, Before: false, 1)));
        Assert.Equal(["a", "c", "d", "b"], Installed(new CollectionRule(3, Before: true, 1)));
        Assert.Empty(_log);
    }

    [Fact]
    public void ModsInACircleKeepTheManifestOrderAndAreNamed()
    {
        var installed = Installed(
            new CollectionRule(1, true, 2), new CollectionRule(2, true, 1), new CollectionRule(3, true, 1),
            new CollectionRule(0, true, 0), new CollectionRule(9, true, 0));

        Assert.Equal(["a", "d", "b", "c"], installed);
        Assert.EndsWith("b, c", Assert.Single(_log));
    }

    [Fact]
    public void ALongChainOfRulesIsOrdered()
    {
        var mods = Enumerable.Range(0, 10_000).Select(i => Mod(i.ToString())).ToList();
        var rules = Enumerable.Range(1, 9_999).Select(i => new CollectionRule(i, true, i - 1)).ToList();

        var recipe = Translate(new CollectionManifest { Mods = mods, Rules = rules }).Recipe;

        Assert.Equal(mods.Select(m => m.Name), recipe.Mods.Select(m => m.Name));
    }

    [Fact]
    public void EveryRowOfTheTableReachesTheRecipeAndPassesTheCheck()
    {
        var md5 = new string('a', 32);
        var choices = new FomodPreset { Steps = [new() { Name = "s" }] };
        var manifest = new CollectionManifest
        {
            Domain = "SkyrimSpecialEdition",
            Mods =
            [
                Mod("nexus", new CollectionSource.NexusFile("", 10, 20) { Md5 = md5, Size = 5, FileName = "n.7z" })
                    with { Choices = choices, Files = [new("a.esp", md5)], Optional = true },
                Mod("bundled", new CollectionSource.Bundled("in/side.zip", typeof(CollectionTranslator).Assembly.Location)),
                Mod("page", new CollectionSource.Elsewhere("https://example.invalid/p", "Take the blue one.")),
                Mod("manual", new CollectionSource.Elsewhere("file:///etc/passwd", "Ask the author.")),
            ],
            Plugins = [new("B.esp", true), new("A.esm", false)],
            Extras = [new(ExtraKind.LootRules, []), new(ExtraKind.BinaryPatches, [0, 0, 7])],
        };

        var translated = Translate(manifest);
        var mods = translated.Recipe.Mods.Reverse().ToList();
        var packages = mods.Select(m => Assert.Single(m.Packages)).ToList();

        Assert.Equal(new ModOrigin("nexus", "skyrimspecialedition/mods/10/files/20"), packages[0].Origin);
        Assert.Equal(new RecipePackageFile("n.7z", 5, Md5: md5), packages[0].File);
        Assert.Equal(choices.ToChoices(), packages[0].Choices);
        Assert.Equal([new RecipeContentFile("a.esp", md5)], packages[0].Contents);
        Assert.Equal([true, false, false, false], mods.Select(m => m.Optional));
        var bundled = Assert.Single(translated.Files);
        Assert.Equal(bundled.Entry, packages[1].LocalFile);
        Assert.Equal("local/1/in_side.zip", bundled.Entry);
        Assert.Equal(new RecipePage("https://example.invalid/p", "Take the blue one."), packages[2].Page);
        Assert.Equal(new RecipePage(null, "Ask the author."), packages[3].Page);
        Assert.Equal(["LOOT rules", "Binary patches"], translated.Recipe.NotApplied.Select(n => n.What));
        Assert.Equal(["nexus"], translated.Recipe.NotApplied[1].Mods);

        var order = translated.Recipe.PluginData["bethesda-tools"]["order"];
        Assert.Equal([new PluginState("B.esp", true), new PluginState("A.esm", false)],
                     JsonSerializer.Deserialize<PluginOrders.StoredOrder>(order)!.Plugins);

        RecipeArchive.CheckAnswer(translated.Recipe, translated.Files, new RecipeLimits(long.MaxValue));
    }
}
