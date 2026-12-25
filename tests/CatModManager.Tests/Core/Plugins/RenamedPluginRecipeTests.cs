using System.Collections.Generic;
using CatModManager.Core.Plugins;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Core.Plugins;

public class RenamedPluginRecipeTests
{
    private static Recipe With(params (string Plugin, string Key, string Value)[] data)
    {
        var plugins = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        foreach (var (plugin, key, value) in data)
        {
            if (!plugins.TryGetValue(plugin, out var values))
                plugins[plugin] = values = new Dictionary<string, string>();
            ((Dictionary<string, string>)values)[key] = value;
        }
        return new Recipe { Game = new(Definition: null, "game.exe"), PluginData = plugins };
    }

    [Fact]
    public void AnOldIdIsReadAsTheNewOne()
    {
        var read = RenamedPlugins.Apply(With(("bethesda-tools", "order", "1")));

        Assert.Equal("1", read.PluginData["CmmPlugin.BethesdaTools"]["order"]);
        Assert.Single(read.PluginData);
    }

    [Fact]
    public void TheCurrentIdWinsAndNothingElseIsLost()
    {
        var read = RenamedPlugins.Apply(With(
            ("bethesda-tools", "order", "old"), ("bethesda-tools", "other", "kept"),
            ("CmmPlugin.BethesdaTools", "order", "new")));

        Assert.Equal("new", read.PluginData["CmmPlugin.BethesdaTools"]["order"]);
        Assert.Equal("kept", read.PluginData["CmmPlugin.BethesdaTools"]["other"]);
    }
}
