using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

public sealed class ImportPlanTests
{
    private static RecipePackageEntry Package(string hash, string? result = "a", string? source = null) => new()
    {
        File = new(hash + ".zip", Sha256: hash),
        Result = result == null ? null : [new FileMove(result, result)],
        Origin = source == null ? null : new ModOrigin(source, "1"),
    };

    private static RecipeMod Mod(string name, params RecipePackageEntry[] packages) =>
        new() { Name = name, Version = "2", Packages = packages };

    private static Recipe Of(params RecipeMod[] mods) =>
        new() { Game = new RecipeGame("skyrim", "Skyrim.exe"), Mods = mods };

    private static ImportTarget Target(params GameMod[] mods) =>
        new() { Definition = "skyrim", ExecutablePath = "/g/Skyrim.exe", GameFolder = "/g", Mods = mods };

    private static GameMod Had(long id, string name, params RecipePackageEntry[] packages) =>
        new(id, name, "2", packages);

    [Fact]
    public void AModTheGameHasIsEnabledAndTheWindowKnowsWhy()
    {
        var recipe = Of(
            Mod("exact", Package("a")), Mod("no result here", Package("b", null)),
            Mod("no result there", Package("c")), Mod("by name"), Mod("two", Package("d"), Package("e")));
        var target = Target(
            Had(1, "renamed", Package("A", "A")), Had(2, "x", Package("b")), Had(3, "y", Package("c", null)),
            Had(4, "BY NAME"), Had(5, "z", Package("d"), Package("e")));

        var plan = ImportPlan.For(recipe, target);

        Assert.All(plan.Mods, m => Assert.Equal(ModAction.Enable, m.Action));
        Assert.Equal([1L, 2, 3, 4, 5], plan.Mods.Select(m => m.Existing!.Value));
        Assert.Equal(
            [SameModBy.PackageAndResult, SameModBy.Package, SameModBy.Package, SameModBy.NameAndVersion,
             SameModBy.PackageAndResult],
            plan.Mods.Select(m => m.SameBy!.Value));
        Assert.Equal("renamed", plan.Mods[0].Name);
    }

    [Fact]
    public void AnotherResultOrAnotherSetOfPackagesIsInstalledBeside()
    {
        var recipe = Of(
            Mod("Water", Package("a", "other")), Mod("Stone", Package("b"), Package("c")), Mod("Fire", Package("d")));
        var target = Target(
            Had(1, "Water", Package("a")), Had(2, "Stone", Package("b")), Had(3, "Stone 2"), Had(4, "Fire"));

        var plan = ImportPlan.For(recipe, target);

        Assert.All(plan.Mods, m => Assert.Equal(ModAction.Install, m.Action));
        Assert.Equal(["Water 2", "Stone (2)", "Fire 2"], plan.Mods.Select(m => m.Name));
    }

    [Fact]
    public void TheSurestMatchTakesAModFirstAndOnlyOnce()
    {
        var recipe = Of(Mod("first", Package("a", null)), Mod("second", Package("a")));

        var plan = ImportPlan.For(recipe, Target(Had(1, "had", Package("a"))));

        Assert.Equal([ModAction.Install, ModAction.Enable], plan.Mods.Select(m => m.Action));
    }

    [Fact]
    public void WhatIsMissingComesFromTheFirstPlaceThatHasIt()
    {
        var recipe = Of(
            Mod("downloaded", Package("a", source: "nexus")), Mod("bundled", new RecipePackageEntry { LocalFile = "local/b" }),
            Mod("queued", Package("c", source: "nexus")), Mod("unknown source", Package("d", source: "elsewhere")),
            Mod("nothing"));
        var target = Target() with { Downloads = [new("/d/a.zip", "A", null)], Sources = ["nexus"] };

        var packages = ImportPlan.For(recipe, target).Mods.Select(m => Assert.Single(m.Packages)).ToList();

        Assert.Equal(
            [PackageSource.DownloadsFolder, PackageSource.Recipe, PackageSource.Download, PackageSource.PointAtFile,
             PackageSource.PointAtFile],
            packages.Select(p => p.Source));
        Assert.Equal(["/d/a.zip", "local/b", null, null, null], packages.Select(p => p.Path));
    }

    [Fact]
    public void AnOptionalModIsLeftOutUnlessChosen()
    {
        var recipe = Of(Mod("a") with { Optional = true }, Mod("b") with { Optional = true });

        var plan = ImportPlan.For(recipe, Target(), new HashSet<int> { 1 });

        Assert.Equal([ModAction.LeaveOut, ModAction.Install], plan.Mods.Select(m => m.Action));
    }

    [Fact]
    public void MountPointsAreRecognisedByPathAndMissingPluginsNamed()
    {
        var recipe = Of() with
        {
            MountPoints = [new("Data", "Data"), new("Root", ""), new("Bin", "bin/x64"), new("Saves", null)],
            PluginData = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["here"] = new Dictionary<string, string>(),
                ["gone"] = new Dictionary<string, string>(),
            },
        };
        var target = Target() with
        {
            MountPoints = [new MountPointDef("d", "Other name", "data"), new MountPointDef("r", "Game", "/g/")],
            Plugins = ["here"],
        };

        var plan = ImportPlan.For(recipe, target);

        Assert.Equal(
            [(MountPointAction.Use, "d"), (MountPointAction.Use, "r"), (MountPointAction.Create, null),
             (MountPointAction.ChooseFolder, null)],
            plan.MountPoints.Select(m => (m.Action, m.Id)));
        Assert.Equal(["gone"], plan.MissingPlugins);
    }

    [Theory]
    [InlineData("skyrim", "Other.exe", true)]
    [InlineData("fallout", "Skyrim.exe", false)]
    [InlineData("generic", "skyrim.EXE", true)]
    [InlineData(null, "Other.exe", false)]
    public void TheGameIsToldByItsDefinitionOrElseByItsExecutable(string? definition, string executable, bool same)
    {
        var target = new ImportTarget { Definition = definition, ExecutablePath = "C:\\g\\" + executable };

        var refusal = Record.Exception(() => ImportPlan.For(Of(), target));

        Assert.Equal(same, refusal == null);
    }
}
