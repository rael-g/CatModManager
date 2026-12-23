using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Tests.Pictures;

/// <summary>
/// The content the screens are drawn with, by default under a fixed root so that no path on screen
/// changes between runs.
/// </summary>
internal static class ScreenFixture
{
    public const string Root = "/tmp/cmm-visual-fixture";
    public const string ProfileName = "Default";
    public const string SelectedMod = "Better Textures";

    public static string DataHome => Path.Combine(Root, "data");

    public static async Task SeedAsync(string root = Root)
    {
        string game = Path.Combine(root, "game");
        string mods = Path.Combine(root, "mods");
        string capture = OverwriteFolder.PathFor(mods, ProfileName, "data");

        Write(game, "FixtureGame.exe", "");
        Write(game, "Data/textures/water.dds", "original");
        Write(mods, "Better Textures/textures/water.dds", "better");
        Write(mods, "Better Textures/textures/stone.dds", "stone");
        Write(mods, "Better Textures/readme.txt", "readme");
        Write(mods, "Water Overhaul/textures/water.dds", "overhaul");
        Write(mods, "Disabled Mod/meshes/rock.nif", "rock");
        Write(mods, "Pinned Patch/patch.esp", "patch");
        Write(capture, "saves/save1.dat", "save");
        Write(capture, "logs/session.txt", "session");
        Directory.CreateDirectory(Path.Combine(root, "downloads"));

        var db = new AppDatabase(new CatPathService(Path.Combine(root, "data")));

        var installation = new Game
        {
            DisplayName = "Fixture Game",
            BaseDataPath = game,
            ModsFolderPath = mods,
            DownloadsFolderPath = Path.Combine(root, "downloads"),
            GameExecutablePath = Path.Combine(game, "FixtureGame.exe"),
            LaunchArguments = "-windowed",
            UserMountPoints = [new MountPointDef("data", "Data", "Data")],
            ExternalTools =
            [
                new ExternalTool
                {
                    Name = "Mod Editor",
                    ExecutablePath = Path.Combine(game, "tools", "editor.exe"),
                    Arguments = "--project data",
                    MountBeforeLaunch = true,
                },
            ],
        };
        long gameId = await new SqliteGameService(db).SaveGameAsync(installation);

        await new SqliteGlobalToolService(db).SaveToolsAsync(
            [new ExternalTool { Name = "Save Cleaner", ExecutablePath = "save-cleaner", IsGlobal = true }]);

        var better = Mod(mods, "Better Textures", "Graphics", "2.1.0");
        better.JoinGroup("Essential");

        var disabled = Mod(mods, "Disabled Mod", "Meshes", "0.9.0");
        disabled.IsEnabled = false;

        var pinned = Mod(mods, "Pinned Patch", "Fixes", "1.0.3");
        pinned.IsPinned = true;

        var captured = new Mod(Path.GetFileName(capture), capture, 0)
        {
            MountPointId = "data",
            IsOverwrite = true,
            IsPinned = true,
        };

        List<Mod> order = [captured, pinned, Mod(mods, "Water Overhaul", "Graphics", "1.4.0"), better, disabled];
        for (int i = 0; i < order.Count; i++)
            order[i].Priority = order.Count - 1 - i;

        await new SqliteOverwriteRegistry(db).RegisterAsync(gameId, capture, "data");
        await new SqliteProfileService(db).SaveProfileAsync(
            new Profile { Name = ProfileName, GameId = gameId, Mods = order });
    }

    private static Mod Mod(string mods, string name, string group, string version) =>
        new(name, Path.Combine(mods, name), 0, group, version);

    private static void Write(string root, string relative, string content)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
