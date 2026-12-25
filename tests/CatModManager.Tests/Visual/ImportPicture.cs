using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Pictures;

/// <summary>A recipe with something of every kind the import window shows, for the fixture game.</summary>
internal static class ImportPicture
{
    public const string Source = "picture";

    public static string Write()
    {
        var shared = Directory.CreateDirectory(Path.Combine(ScreenFixture.Root, "shared")).FullName;
        var program = Path.Combine(shared, "tool.exe");
        var settings = Path.Combine(shared, "settings.ini");
        File.WriteAllText(program, "MZ");
        File.WriteAllText(settings, "[display]");

        var recipe = new Recipe
        {
            Game = new RecipeGame(null, "FixtureGame.exe"),
            Instructions = "Start a new game after importing.\n\n" +
                           "The water mods need the launch option -windowed. Read the notes of each mod.",
            MountPoints =
            [
                new RecipeMountPoint("Data", "Data"), new RecipeMountPoint("Script Extender", "extender"),
                new RecipeMountPoint("Saved Games", null),
            ],
            Mods =
            [
                new RecipeMod { Name = "Better Textures", Version = "2.1.0", Groups = ["Graphics"] },
                new RecipeMod { Name = "Water Overhaul", Version = "1.4.0", Packages = [Here("water")] },
                new RecipeMod { Name = "Survival Core", Version = "3.2", Packages = [Fetched("core", 1)] },
                new RecipeMod
                {
                    Name = "A Very Long Name Of A Mod That Has To Wrap Onto A Second Line Of The Window",
                    Version = "10.0.1-beta", Packages = [Fetched("long", 2)],
                },
                new RecipeMod
                {
                    Name = "Lanterns of the North", Version = "1.0",
                    Instructions = "Pick the file without the plugin.",
                    Packages =
                    [
                        new RecipePackageEntry
                        {
                            File = new RecipePackageFile("lanterns.7z", 10, Md5: new string('a', 32)),
                            Page = new RecipePage("https://example.invalid/lanterns",
                                "Download \"Main file, no plugin\" from the author's page."),
                        },
                    ],
                },
                new RecipeMod { Name = "Snow Textures", Version = "2.0", Optional = true, Packages = [Fetched("snow", 3)] },
            ],
            NotApplied = [new RecipeNotApplied("INI tweaks", ["Survival Core", "Lanterns of the North"])],
            PluginData = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["load-order-tools"] = new Dictionary<string, string> { ["order"] = "{}" },
            },
        };

        var file = Path.Combine(shared, "Survival.cmmrecipe");
        RecipeArchive.Write(file, recipe,
        [
            new RecipeAttachment("files/0/tool.exe", program),
            new RecipeAttachment("files/0/settings.ini", settings),
            new RecipeAttachment("files/2/profile.sav", settings),
        ]);
        return file;
    }

    private static RecipePackageEntry Here(string name)
    {
        var path = Path.Combine(ScreenFixture.Root, "downloads", name + ".zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry(name + ".txt").Open()))
            writer.Write(name);

        return new RecipePackageEntry
        {
            File = new RecipePackageFile(name + ".zip",
                Sha256: Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))),
            Result = [new FileMove(name + ".txt", name + ".txt")],
        };
    }

    private static RecipePackageEntry Fetched(string name, int id) => new()
    {
        File = new RecipePackageFile(name + ".zip", 10, Md5: new string((char)('0' + id), 32)),
        Origin = new ModOrigin(Source, $"file/{id}"),
    };
}
