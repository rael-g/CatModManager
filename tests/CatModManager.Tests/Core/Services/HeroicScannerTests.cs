using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// The fixture is shaped after a real Heroic configuration folder: the Epic library keyed by app
/// name, the sideload library under "games", and the per-game settings nested under the app name a
/// second time.
/// </summary>
[Integration]
public class HeroicScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-heroic-" + Guid.NewGuid());

    private void Write(string relativePath, string contents)
    {
        string full = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, contents);
    }

    private HeroicScanner Scanner() => new(new PhysicalFileService(), _root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void FindsAnEpicGame_WithItsPrefix()
    {
        Write("legendaryConfig/legendary/installed.json", """
        {
          "aaa111": {
            "app_name": "aaa111",
            "title": "Genshin Impact",
            "install_path": "/mnt/games/EpicGames/GenshinImpact",
            "executable": "launcher_epic.exe"
          }
        }
        """);
        Write("GamesConfig/aaa111.json", """
        { "aaa111": { "winePrefix": "/home/u/Games/Heroic/Prefixes/Genshin Impact" } }
        """);

        var found = Assert.Single(Scanner().Scan(CancellationToken.None));

        Assert.Equal("Genshin Impact", found.Name);
        Assert.Equal("/mnt/games/EpicGames/GenshinImpact", found.InstallDir);
        Assert.Equal(Path.Combine("/mnt/games/EpicGames/GenshinImpact", "launcher_epic.exe"), found.ExePath);
        Assert.Equal("/home/u/Games/Heroic/Prefixes/Genshin Impact", found.WinePrefix);
    }

    /// <summary>A sideloaded game is managed from its folder, not from wherever the .exe sits.</summary>
    [Fact]
    public void FindsASideloadedGame_UnderItsOwnFolder()
    {
        Write("sideload_apps/library.json", """
        {
          "games": [
            {
              "app_name": "bbb222",
              "title": "XXMI",
              "folder_name": "/home/u/Games/XXMI-Launcher",
              "install": { "executable": "/home/u/Games/XXMI-Launcher/Resources/Bin/XXMI Launcher.exe" }
            }
          ]
        }
        """);

        var found = Assert.Single(Scanner().Scan(CancellationToken.None));

        Assert.Equal("XXMI", found.Name);
        Assert.Equal("/home/u/Games/XXMI-Launcher", found.InstallDir);
        Assert.Null(found.WinePrefix);
    }

    /// <summary>
    /// The GOG library says where, and the file next to the game says what it is called and what to
    /// run. Neither half is enough alone.
    /// </summary>
    [Fact]
    public void FindsAGogGame_NamedAndLaunchedFromTheFileBesideIt()
    {
        string install = Path.Combine(_root, "games", "Grim Fandango Remastererd");
        Write("gog_store/installed.json", $$"""
        {
          "installed": [
            { "appName": "1207667183", "install_path": {{JsonSerializer.Serialize(install)}},
              "executable": "", "is_dlc": false }
          ]
        }
        """);
        Write(Path.Combine(install, "goggame-1207667183.info"), """
        {
          "gameId": "1207667183",
          "name": "Grim Fandango Remastered",
          "playTasks": [
            { "category": "document", "type": "URLTask", "name": "Support",
              "link": "http://www.gog.com/support" },
            { "category": "game", "isPrimary": true, "type": "FileTask",
              "name": "Grim Fandango Remastered", "path": "GrimFandango.exe" }
          ]
        }
        """);
        Write("GamesConfig/1207667183.json", """
        { "1207667183": { "winePrefix": "/home/u/Games/Heroic/Prefixes/Grim Fandango Remastered" } }
        """);

        var found = Assert.Single(Scanner().Scan(CancellationToken.None));

        Assert.Equal("Grim Fandango Remastered", found.Name);
        Assert.Equal(install, found.InstallDir);
        Assert.Equal(Path.Combine(install, "GrimFandango.exe"), found.ExePath);
        Assert.Equal("/home/u/Games/Heroic/Prefixes/Grim Fandango Remastered", found.WinePrefix);
    }

    /// <summary>
    /// The install record alone carries no title and no executable, so a game whose <c>.info</c> is
    /// missing still has to come out — with the folder standing in for the name.
    /// </summary>
    [Fact]
    public void AGogGameWithoutItsInfoFile_IsStillFound()
    {
        string install = Path.Combine(_root, "games", "Beneath a Steel Sky");
        Directory.CreateDirectory(install);
        Write("gog_store/installed.json", $$"""
        { "installed": [ { "appName": "9999", "install_path": {{JsonSerializer.Serialize(install)}} } ] }
        """);

        var found = Assert.Single(Scanner().Scan(CancellationToken.None));

        Assert.Equal("Beneath a Steel Sky", found.Name);
        Assert.Equal("", found.ExePath);
    }

    /// <summary>A DLC is installed under its own entry and is not a game to manage mods for.</summary>
    [Fact]
    public void AGogDlc_IsNotAGame()
    {
        Write("gog_store/installed.json", """
        { "installed": [ { "appName": "8888", "install_path": "/games/Some DLC", "is_dlc": true } ] }
        """);

        Assert.Empty(Scanner().Scan(CancellationToken.None));
    }

    /// <summary>
    /// Heroic keeps settings for games that are no longer installed. Nothing points at them, so
    /// nothing should come out of them.
    /// </summary>
    [Fact]
    public void ASettingsFileWithNoGameBehindItIsNotAGame()
    {
        Write("GamesConfig/ccc333.json", """
        { "ccc333": { "winePrefix": "/home/u/Games/Heroic/Prefixes/Gone" } }
        """);

        Assert.Empty(Scanner().Scan(CancellationToken.None));
    }

    [Fact]
    public void NoHeroicInstalled_IsNotAnError()
    {
        Assert.Empty(new HeroicScanner(new PhysicalFileService(), _root + "-absent")
            .Scan(CancellationToken.None));
    }

    /// <summary>A library file half-written by a running Heroic must not take the scan down.</summary>
    [Fact]
    public void UnreadableJson_IsSkipped()
    {
        Write("legendaryConfig/legendary/installed.json", "{ \"aaa111\": ");

        Assert.Empty(Scanner().Scan(CancellationToken.None));
    }
}
