using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

public sealed class ExportStateTests
{
    private static RecipePackageEntry Package(bool origin, bool result, bool hash = true) => new()
    {
        File = new("a.zip", Sha256: hash ? "aa" : null),
        Origin = origin ? new ModOrigin("nexus", "1") : null,
        Result = result ? [new FileMove("a", "a")] : null,
    };

    [Theory]
    [InlineData(true, true, true, ExportState.Complete)]
    [InlineData(true, true, false, ExportState.Complete)]
    [InlineData(false, true, true, ExportState.NoOrigin)]
    [InlineData(false, true, false, ExportState.Neither)]
    [InlineData(true, false, true, ExportState.NoResult)]
    [InlineData(false, false, true, ExportState.Neither)]
    public void EachRowOfTheTable(bool origin, bool result, bool hash, ExportState state) =>
        Assert.Equal(state, ExportStates.Of(new RecipeMod { Packages = [Package(origin, result, hash)] }));

    [Fact]
    public void AModIsAsBadAsItsWorstPackage()
    {
        var mod = new RecipeMod { Packages = [Package(true, false), Package(false, true), Package(true, true)] };

        Assert.Equal(ExportState.NoResult, ExportStates.Of(mod));
        Assert.Equal(ExportState.Neither, ExportStates.Of(new RecipeMod()));
    }
}
