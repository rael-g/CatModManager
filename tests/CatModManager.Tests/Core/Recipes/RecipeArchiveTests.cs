using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

[Integration]
public sealed class RecipeArchiveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-recipe-" + Path.GetRandomFileName());
    private static readonly RecipeLimits Limits = new(1 << 20) { WindowsNames = false };

    public RecipeArchiveTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private const string Game = "\"game\":{\"executable\":\"Game.exe\"}";

    private static string Json(string mods = "") => $"{{\"format\":1,{Game},\"mods\":[{mods}]}}";

    private static string Mod(string package) => $"{{\"name\":\"m\",\"version\":\"1\",\"packages\":[{package}]}}";

    private static string Moves(string source, string destination) =>
        Mod($"{{\"result\":[{{\"source\":\"{source}\",\"destination\":\"{destination}\"}}]}}");

    private string Zip(params (string Name, string Text)[] entries) => ZipWith(0, entries);

    private string ZipWith(int attributes, params (string Name, string Text)[] entries)
    {
        var path = Path.Combine(_root, Path.GetRandomFileName() + ".cmmrecipe");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            var entry = zip.CreateEntry(name);
            if (name != RecipeArchive.JsonEntry) entry.ExternalAttributes = attributes;
            using var stream = entry.Open();
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
        return path;
    }

    [Fact]
    public void WhatIsWrittenIsReadAndExtracted()
    {
        var override_ = Path.Combine(_root, "game.ini");
        File.WriteAllText(override_, "settings");
        var recipe = new Recipe
        {
            Game = new RecipeGame("skyrim", "SkyrimSE.exe"),
            MountPoints = [new RecipeMountPoint("Data", "Data"), new RecipeMountPoint("Documents", null)],
            Mods =
            [
                new RecipeMod
                {
                    Name = "Water", Version = "2", Groups = ["Visuals"], Pinned = true, MountPoint = 1, Optional = true,
                    Packages =
                    [
                        new RecipePackageEntry
                        {
                            File = new("water.zip", 12, new string('a', 64), new string('b', 32)),
                            Origin = new ModOrigin("nexus", "1/2"),
                            Result = [new FileMove("a\\b.dds", "textures\\b.dds")],
                            Choices = new InstallerChoices("fomod", "{}"),
                        },
                        new RecipePackageEntry
                        {
                            LocalFile = "local/extra.zip",
                            Page = new RecipePage("https://example.invalid/x", "click"),
                        },
                    ],
                },
            ],
            PluginData = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["bethesda"] = new Dictionary<string, string> { ["order"] = "[1]" },
            },
            NotApplied = [new RecipeNotApplied("INI tweaks", ["Water"])],
        };
        var path = Path.Combine(_root, "out.cmmrecipe");

        RecipeArchive.Write(path, recipe,
            [new("files/0/game.ini", override_), new("local/extra.zip", override_)]);
        var read = RecipeArchive.Read(path, Limits);
        var folder = Path.Combine(_root, "unpacked");
        RecipeArchive.Extract(path, folder, Limits);

        Assert.Equivalent(recipe, read.Recipe, strict: true);
        Assert.Equal(["files/0/game.ini", "local/extra.zip"], read.Files);
        Assert.Equal("settings", File.ReadAllText(Path.Combine(folder, "files", "0", "game.ini")));
        Assert.False(File.Exists(Path.Combine(folder, RecipeArchive.JsonEntry)));
    }

    public static TheoryData<string, string> Refused => new()
    {
        { "{", "broken" },
        { "[]", "format number" },
        { "{\"format\":2,\"anything\":1}", "newer version" },
        { "{\"format\":1,\"format\":1}", "broken" },
        { "{\"format\":1}", "which game" },
        { $"{{\"format\":1,{Game},\"mods\":null}}", "list of mods" },
        { Json("null"), "no name" },
        { Json("{\"name\":\"m\",\"version\":null}"), "version" },
        { Json("{\"name\":\"m\",\"version\":\"\",\"mountPoint\":0}"), "mount point" },
        { Json(Mod("{\"file\":{\"name\":\"../a.zip\"}}")), "file name" },
        { Json(Mod("{\"file\":{\"name\":\"a.zip\",\"size\":-1}}")), "size or hash" },
        { Json(Mod("{\"file\":{\"name\":\"a.zip\",\"md5\":\"zz\"}}")), "size or hash" },
        { Json(Mod("{\"origin\":{\"source\":\"nexus\"}}")), "origin" },
        { Json(Mod("{\"page\":{\"url\":\"file:///etc/passwd\",\"text\":\"\"}}")), "web address" },
        { Json(Mod("{\"page\":{\"text\":\" \"}}")), "instructions" },
        { Json().Replace("\"format\":1,", "\"format\":1,\"instructions\":\"" + new string('a', 8193) + "\","), "too long" },
        { Json("{\"name\":\"m\",\"version\":\"1\",\"instructions\":\"" + new string('a', 8193) + "\"}"), "too long" },
        { Json(Mod("{\"contents\":[{\"destination\":\"../x\",\"md5\":\"" + new string('a', 32) + "\"}]}")), "outside" },
        { Json(Mod("{\"contents\":[{\"destination\":\"x\"}]}")), "destination or hash" },
        { Json(Mod("{\"contents\":[],\"result\":[]}")), "two lists" },
        { Json(Mod("{\"localFile\":\"local/absent.zip\"}")), "does not hold" },
        { Json(Mod("{\"localFile\":\"files/a.zip\"}")), "not under" },
        { Json(Moves("../x", "x")), "outside" },
        { Json(Moves("x", "a/../../x")), "outside" },
        { Json(Moves("x", "a\\\\..\\\\x")), "outside" },
        { Json(Moves("/etc/passwd", "x")), "outside" },
        { Json(Moves("x", "\\\\\\\\server\\\\x")), "outside" },
        { Json(Moves("x", "C:\\\\x")), "outside" },
        { $"{{\"format\":1,{Game},\"mountPoints\":[{{\"name\":\"n\",\"path\":\"../up\"}}]}}", "outside" },
        { $"{{\"format\":1,{Game},\"pluginData\":{{\"p\":null}}}}", "plugin data" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void ABadRecipeIsRefusedWithAReason(string json, string reason)
    {
        var error = Assert.Throws<RecipeException>(() => RecipeArchive.Read(Zip(("recipe.json", json)), Limits));

        Assert.Contains(reason, error.Message);
    }

    [Theory]
    [InlineData("../escape", "outside")]
    [InlineData("files/../../escape", "outside")]
    [InlineData("files\\..\\..\\escape", "outside")]
    [InlineData("/etc/escape", "outside")]
    [InlineData("C:/escape", "outside")]
    [InlineData("elsewhere/a", "does not belong")]
    [InlineData("files//a", "plain path")]
    [InlineData("FILES/x", "does not belong")]
    public void AnEntryThatLeavesItsFolderIsRefusedAndNothingIsWritten(string entry, string reason)
    {
        var path = Zip(("recipe.json", Json()), (entry, "bad"));
        var folder = Path.Combine(_root, "unpacked");

        var error = Assert.Throws<RecipeException>(() => RecipeArchive.Extract(path, folder, Limits));

        Assert.Contains(reason, error.Message);
        Assert.False(Directory.Exists(folder));
        Assert.False(File.Exists(Path.Combine(_root, "escape")));
    }

    [Theory]
    [InlineData("files/a", "files/a", "twice")]
    [InlineData("files/a", "files\\A", "twice")]
    [InlineData("files/a", "files/a/b", "both a file and a folder")]
    public void EntriesThatCollideAreRefused(string one, string other, string reason)
    {
        var path = Zip(("recipe.json", Json()), (one, "1"), (other, "2"));

        Assert.Contains(reason, Assert.Throws<RecipeException>(() => RecipeArchive.Read(path, Limits)).Message);
    }

    [Fact]
    public void ALinkIsRefused()
    {
        const int symbolicLink = unchecked((int)0xA1FF0000);
        var path = ZipWith(symbolicLink, ("recipe.json", Json()), ("files/a", "/etc/passwd"));

        Assert.Contains("link", Assert.Throws<RecipeException>(() => RecipeArchive.Read(path, Limits)).Message);
    }

    [Theory]
    [InlineData("files/a:b")]
    [InlineData("files/NUL.txt")]
    [InlineData("files/trailing.")]
    public void ANameWindowsDoesNotTakeIsRefusedThere(string entry)
    {
        var path = Zip(("recipe.json", Json()), (entry, "1"));

        RecipeArchive.Read(path, Limits);
        Assert.Throws<RecipeException>(() => RecipeArchive.Read(path, Limits with { WindowsNames = true }));
    }

    [Theory]
    [InlineData("ab:c")]
    [InlineData("CON.txt")]
    [InlineData("a\\u0000b")]
    public void ANameTheSystemDoesNotTakeInAResultDoesNotRefuseTheRecipe(string destination)
    {
        var path = Zip(("recipe.json", Json(Moves("x", destination) + "," + Moves("x", "fine"))));

        Assert.Equal(2, RecipeArchive.Read(path, Limits with { WindowsNames = true }).Recipe.Mods.Count);
    }

    [Fact]
    public void ABombIsRefusedAgainstTheLimit()
    {
        var path = Zip(("recipe.json", Json()), ("files/big", new string('0', 100_000)));
        var folder = Path.Combine(_root, "unpacked");
        Directory.CreateDirectory(folder);

        var error = Assert.Throws<RecipeException>(
            () => RecipeArchive.Extract(path, folder, Limits with { MaxUnpackedBytes = 50_000 }));

        Assert.Contains("more than fits", error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public void WhatIsNotAZipOrNotThereIsRefused()
    {
        var path = Path.Combine(_root, "broken.cmmrecipe");
        File.WriteAllText(path, "not a zip");

        Assert.Throws<RecipeException>(() => RecipeArchive.Read(path, Limits));
        Assert.Throws<RecipeException>(() => RecipeArchive.Read(path + ".absent", Limits));
        Assert.Throws<RecipeException>(() => RecipeArchive.Read(Zip(("files/a", "1")), Limits));
    }

    [Fact]
    public void ARecipeFromElsewhereAndItsFilesAreHeldToTheSameRules()
    {
        var bundled = Path.Combine(_root, "bundled.zip");
        File.WriteAllText(bundled, "1234");
        var recipe = new Recipe
        {
            Game = new RecipeGame(null, "Game.exe"),
            Mods = [new RecipeMod { Name = "m", Packages = [new() { LocalFile = "local/b.zip" }] }],
        };
        void Check(Recipe checking, RecipeLimits limits, params RecipeAttachment[] files) =>
            RecipeArchive.CheckAnswer(checking, files, limits);

        Check(recipe, Limits, new RecipeAttachment("local/b.zip", bundled));
        Assert.Throws<RecipeException>(() => Check(recipe, Limits));
        Assert.Throws<RecipeException>(() => Check(recipe, Limits, new RecipeAttachment("local/b.zip", bundled + ".absent")));
        Assert.Throws<RecipeException>(() => Check(recipe, Limits, new RecipeAttachment("local/../b.zip", bundled)));
        Assert.Throws<RecipeException>(
            () => Check(recipe, Limits with { MaxUnpackedBytes = 3 }, new RecipeAttachment("local/b.zip", bundled)));
        Assert.Throws<RecipeException>(
            () => Check(recipe with { Format = 2 }, Limits, new RecipeAttachment("local/b.zip", bundled)));
    }

    [Fact]
    public void AFailedWriteLeavesNothing()
    {
        var path = Path.Combine(_root, "out.cmmrecipe");
        var recipe = new Recipe { Game = new RecipeGame(null, "Game.exe") };

        Assert.Throws<RecipeException>(
            () => RecipeArchive.Write(path, recipe, [new("files/a", Path.Combine(_root, "absent"))]));

        Assert.Empty(Directory.EnumerateFiles(_root));
    }
}
