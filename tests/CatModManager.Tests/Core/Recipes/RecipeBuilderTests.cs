using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

[Integration]
public sealed class RecipeBuilderTests : IDisposable
{
    private const string User = "zelda";
    private const string Home = "/home/zelda";
    private const string Secret = "/home/zelda/Private Things/secret.bin";
    private const string Windows = "C:\\Users\\zelda\\secret.bin";
    private const string Hidden = "Disabled Mod Name";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-build-" + Path.GetRandomFileName());

    public RecipeBuilderTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void NoPathAndNoUserNameReachTheFileFromAnyField()
    {
        var source = Path.Combine(_root, "override");
        File.WriteAllText(source, "settings");
        var tainted = $"{User} {Secret} {Windows}";
        var entry = new RecipePackageEntry
        {
            File = new(Secret, 1, Secret, Windows),
            Origin = new ModOrigin(tainted, Secret),
            Result = [new FileMove(Secret, Windows)],
            Choices = new InstallerChoices(tainted, "{\"path\":\"C:\\\\Users\\\\ze\\u006cda\\\\x\"}"),
            LocalFile = Secret,
            Page = new RecipePage(Secret, tainted),
        };
        var profile = new ExportProfile
        {
            Definition = tainted,
            ExecutablePath = Home + "/games/" + User + ".exe",
            GameFolder = Home + "/games/it",
            UserName = User,
            PrivateFolders = [Home, "/srv/elsewhere"],
            MountPoints =
            [
                new MountPointDef(Secret, tainted, Home + "/games/it/" + User),
                new MountPointDef(User, "/srv/elsewhere/Saves", Secret),
            ],
            Mods =
            [
                new ExportMod(tainted, tainted, [tainted, Secret], true, true, User, [entry]),
                new ExportMod(Hidden, "1", [Hidden], false, false, Secret, [entry]),
            ],
            Overrides = [new(Secret, $"{User}/save.dat", source), new(User, "plain.ini", source)],
            PluginData = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                [User] = new Dictionary<string, string> { ["a"] = "1" },
                ["plugin"] = new Dictionary<string, string>
                {
                    [Secret] = "1", ["b"] = $"\"{Home}/x\"", ["c"] = "[\"Skyrim.esm\"]",
                },
            },
        };

        var built = RecipeBuilder.Build(profile);
        var path = Path.Combine(_root, "out.cmmrecipe");
        RecipeArchive.Write(path, built.Recipe, built.Attachments);

        var everything = new StringBuilder(Encoding.Latin1.GetString(File.ReadAllBytes(path)));
        using (var zip = ZipFile.OpenRead(path))
            foreach (var file in zip.Entries)
            {
                using var reader = new StreamReader(file.Open());
                everything.AppendLine(file.FullName).AppendLine(reader.ReadToEnd());
            }
        var written = everything.ToString();
        foreach (var forbidden in new[] { User, "/home", "Users", "/srv", "Private Things", Hidden })
            Assert.DoesNotContain(forbidden, written, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Skyrim.esm", written);
        Assert.Equal("files/0/plain.ini", Assert.Single(built.Attachments).Entry);
        Assert.NotEmpty(built.Withheld);
    }

    [Fact]
    public void TheEnabledModsKeepTheirOrderDataAndMountPoints()
    {
        var entry = new RecipePackageEntry
        {
            File = new("Water and Stone-12-1.zip", 3, new string('a', 64), new string('b', 32)),
            Origin = new ModOrigin("nexus", "12/34"),
            Result = [new FileMove("Data/textures/a.dds", "textures/a.dds")],
            Choices = new InstallerChoices("fomod", "{\"step\":1}"),
        };
        var profile = new ExportProfile
        {
            Definition = "generic",
            ExecutablePath = "C:\\Games\\It\\It.exe",
            GameFolder = "/games/it",
            UserName = "it-is-not-there",
            MountPoints = [new("data", "Data", "Data"), new("root", "Game Root", ""), new("docs", "Saves", "/games/docs")],
            Mods =
            [
                new("First", "1.0", ["Visuals", "Water"], true, true, "root", [entry, new()]),
                new("Off", "1", [], false, false, "docs", []),
                new("Second", "2", [], false, true, null, []),
                new("Third", "3", [], false, true, "gone", []),
            ],
        };

        var built = RecipeBuilder.Build(profile);

        Assert.Equal(new RecipeGame(null, "It.exe"), built.Recipe.Game);
        Assert.Equal(["First", "Second", "Third"], built.Recipe.Mods.Select(m => m.Name));
        Assert.Equal([new RecipeMountPoint("Game Root", ""), new RecipeMountPoint("Data", "Data")],
                     built.Recipe.MountPoints);
        Assert.Equal([0, 1, 1], built.Recipe.Mods.Select(m => m.MountPoint));
        Assert.Equivalent(entry, built.Recipe.Mods[0].Packages[0], strict: true);
        Assert.True(built.Recipe.Mods[0].Pinned);
        Assert.Empty(built.Withheld);
    }
}
