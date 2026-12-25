using System;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

public sealed class RecipeInstallDataTests
{
    [Fact]
    public void WhatIsPortableGoesAndComesBackInOrder()
    {
        InstallData[] data =
        [
            new()
            {
                Package = new InstallPackage("a.7z", 3, "sha", "md5"),
                Origin = new ModOrigin("nexus", "game/mods/1/files/2"),
                Result = [new FileMove("Data\\a.esp", "a.esp")],
                Choices = new InstallerChoices("fomod", "{}"),
                Files = [new InstalledFile("a.esp", 3, 4)],
                InstalledAt = DateTimeOffset.UnixEpoch,
            },
            new(),
        ];

        var entries = RecipeInstallData.ToEntries(data);
        var back = RecipeInstallData.ToInstallData(entries);

        Assert.Equal(new RecipePackageFile("a.7z", 3, "sha", "md5"), entries[0].File);
        Assert.Equal(data[0] with { Files = null, InstalledAt = null }, back[0]);
        Assert.Equal(new InstallData(), back[1]);
    }
}
