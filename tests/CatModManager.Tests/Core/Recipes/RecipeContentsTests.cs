using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

[Integration]
public sealed class RecipeContentsTests : IDisposable
{
    private const string Water = "9460370bb0ca1c98a779b1bcc6861c2c";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-contents-" + Path.GetRandomFileName());

    public RecipeContentsTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void EachFileOfTheModIsTakenFromTheFileWithItsContent()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Data"));
        File.WriteAllText(Path.Combine(_root, "Data", "water.dds"), "water");

        var resolved = RecipeContents.Resolve([new("textures/blue.dds", Water.ToUpperInvariant())], _root);

        Assert.Equal([new FileMove("Data\\water.dds", "textures/blue.dds")], resolved.Result);
        Assert.Empty(resolved.Missing);
    }

    [Fact]
    public void AFileThePackageLacksLeavesNoResultAndIsNamed()
    {
        var resolved = RecipeContents.Resolve(
            [new("a", "1"), new("b", "2"), new("c", "3")],
            new Dictionary<string, string> { ["a"] = "1" });

        Assert.Null(resolved.Result);
        Assert.Equal(["b", "c"], resolved.Missing);
    }

    [Fact]
    public void OfFilesWithTheSameContentTheOneNamedMostAlikeIsTaken()
    {
        var held = new Dictionary<string, string>
        {
            ["low\\textures\\a.dds"] = "1",
            ["high\\textures\\b.dds"] = "1",
            ["high\\textures\\a.dds"] = "1",
        };

        var resolved = RecipeContents.Resolve(
            [new("high/textures/a.dds", "1"), new("textures/a.dds", "1"), new("other.dds", "1")], held);

        Assert.Equal(
            ["high\\textures\\a.dds", "high\\textures\\a.dds", "high\\textures\\a.dds"],
            resolved.Result!.Select(m => m.Source));
    }
}
