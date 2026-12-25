using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;
using CmmPlugin.NexusCollections;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusCollections;

public sealed class CollectionTranslatorTests
{
    private static readonly RecipeGame Game = new("skyrim", "SkyrimSE.exe");
    private readonly List<string> _log = [];

    private static CollectionMod Mod(string name, CollectionSource? source = null) =>
        new(name, "1", source ?? new CollectionSource.NexusFile("", 1, 2));

    private RecipeReading Translate(CollectionManifest manifest) =>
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
}
