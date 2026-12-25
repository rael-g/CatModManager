using System;
using System.IO;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

[Integration]
public sealed class RecipeReadersTests : IDisposable
{
    private static readonly RecipeLimits Limits = new(long.MaxValue);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-readers-" + Path.GetRandomFileName());
    private readonly IRecipeReader _reader = Substitute.For<IRecipeReader>();
    private readonly string _folder;
    private readonly string _work;

    public RecipeReadersTests()
    {
        _folder = Directory.CreateDirectory(Path.Combine(_root, "file")).FullName;
        _work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        _reader.CanRead(_folder).Returns(true);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private void Answers(string path, string executable = "Game.exe")
    {
        var recipe = new Recipe { Game = new RecipeGame(null, executable) };
        _reader.Read(_folder, _work).Returns(new RecipeReading(recipe, [new("local/a.zip", path)]));
    }

    private string File(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        System.IO.File.WriteAllText(path, "a");
        return path;
    }

    private RecipeReading? Read() => RecipeReaders.Read([_reader], _folder, _work, Limits);

    [Fact]
    public void AFolderNoReaderTakesIsNotARecipe()
    {
        _reader.CanRead(_folder).Returns(false);

        Assert.Null(Read());
    }

    [Fact]
    public void TheAnswerIsHeldToTheRulesOfAStrangersFile()
    {
        Answers(File("work", "a.zip"));
        Assert.NotNull(Read());

        Answers(File("work", "a.zip"), executable: "");
        Assert.Contains("which game", Assert.Throws<RecipeException>(Read).Message);

        Answers(File("secret"));
        Assert.Contains("this computer", Assert.Throws<RecipeException>(Read).Message);
    }

    [Fact]
    public void AReaderThatFailsIsARecipeThatCannotBeRead()
    {
        _reader.Read(_folder, _work).Returns(_ => throw new InvalidDataException("No mods."));

        Assert.Contains("No mods.", Assert.Throws<RecipeException>(Read).Message);
    }
}
