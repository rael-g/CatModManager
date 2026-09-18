using System;
using System.IO;
using System.Linq;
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
