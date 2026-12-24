using System.Text.Json;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using CmmPlugin.NexusCollections;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusCollections;

public sealed class CollectionManifestReaderTests
{
    [Fact]
    public void WhatAManifestHoldsIsReadAndWhatIsNotReadIsSaid()
    {
        var manifest = CollectionManifestReader.Read("""
            { "info": { "name": "c", "domainName": "skyrimspecialedition" },
              "somethingElse": [],
              "mods": [
                { "name": "a", "version": "2.0", "phase": 1, "optional": true,
                  "source": { "type": "nexus", "modId": 100, "fileId": 200, "fileSize": 7 },
                  "choices": { "type": "fomod", "options": [ { "name": "S", "groups": [
                    { "name": "G", "choices": [ { "name": "O", "idx": 1 } ] } ] } ] } },
                { "name": "b", "source": { "type": "unheard of" } },
                null ] }
            """);

        var recipe = CollectionTranslator.Translate(manifest, new RecipeGame("skyrim", "SkyrimSE.exe"), _ => { }).Recipe;

        Assert.Equal(["b", "a"], recipe.Mods.Select(m => m.Name));
        var package = recipe.Mods[1].Packages[0];
        Assert.Equal("skyrimspecialedition/mods/100/files/200", package.Origin!.Reference);
        Assert.Equal(7, package.File!.Size);
        Assert.Equal(new FomodPresetOption(1, "O"),
                     FomodPreset.Parse(package.Choices!.Data)!.Steps[0].Groups[0].Options[0]);
        Assert.Null(recipe.Mods[0].Packages[0].Origin);
        Assert.NotNull(recipe.Mods[0].Packages[0].Page);
        Assert.Contains("somethingElse", Assert.Single(recipe.NotApplied).What);
        RecipeArchive.CheckAnswer(recipe, [], new RecipeLimits(long.MaxValue));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{ \"mods\": 1 }")]
    public void WhatIsNotAManifestIsRefused(string json) =>
        Assert.ThrowsAny<JsonException>(() => CollectionManifestReader.Read(json));
}
