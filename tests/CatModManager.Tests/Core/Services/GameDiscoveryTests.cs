using CatModManager.Tests.Support;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using NSubstitute;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Core.Services;

namespace CatModManager.Tests.Core.Services;

[Integration]
public class GameDiscoveryTests : IDisposable
{
    private const int BigEnoughToBeTheGame       = 1024 * 1024;
    private const int SmallEnoughToBeALauncher   = 10 * 1024;

    private readonly string _tempDir;
    private readonly IGameSupportService _supportService;

    public GameDiscoveryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CMM_Discovery_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _supportService = Substitute.For<IGameSupportService>();
        _supportService.GetAllSupports().Returns(Enumerable.Empty<IGameSupport>());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }

    [Fact]
    public async Task ScanAsync_CombinesResults_FromMultipleScanners()
    {
        string steamPath = Path.Combine(_tempDir, "SteamGame");
        Directory.CreateDirectory(steamPath);
        string steamExe = Path.Combine(steamPath, "steam_game.exe");
        File.WriteAllBytes(steamExe, new byte[BigEnoughToBeTheGame]);

        string gogPath = Path.Combine(_tempDir, "GogGame");
        Directory.CreateDirectory(gogPath);
        string gogExe = Path.Combine(gogPath, "gog_game.exe");
        File.WriteAllBytes(gogExe, new byte[1024 * 1024]);

        var steamScanner = Substitute.For<IGameScanner>();
        steamScanner.Scan(Arg.Any<CancellationToken>()).Returns(new[] { 
            new GameInstallationInfo("Steam Game", steamExe, steamPath, "Steam", AppId: 123) 
        });

        var gogScanner = Substitute.For<IGameScanner>();
        gogScanner.Scan(Arg.Any<CancellationToken>()).Returns(new[] { 
            new GameInstallationInfo("Gog Game", gogExe, gogPath, "GOG") 
        });

        var service = new GameDiscoveryService(_supportService, new[] { steamScanner, gogScanner });
        var results = await service.ScanAsync();

        Assert.Equal(2, results.Count);
        Assert.Contains(results, r => r.StoreName == "Steam");
        Assert.Contains(results, r => r.StoreName == "GOG");
    }

    [Fact]
    public async Task ScanAsync_UsesHeuristic_WhenExePathIsMissing()
    {
        string gamePath = Path.Combine(_tempDir, "HeuristicGame");
        Directory.CreateDirectory(gamePath);
        string gameExe = Path.Combine(gamePath, "MyGame.exe");
        File.WriteAllBytes(gameExe, new byte[1024 * 1024]);

        var scanner = Substitute.For<IGameScanner>();
        scanner.Scan(Arg.Any<CancellationToken>()).Returns(new[] { 
            new GameInstallationInfo("My Game", "", gamePath, "Test") 
        });

        var service = new GameDiscoveryService(_supportService, new[] { scanner });
        var results = await service.ScanAsync();

        Assert.Single(results);
        Assert.Equal(gameExe, results[0].ExecutablePath);
    }

    /// <summary>
    /// Listing a redistributable is a nuisance; omitting a game is a failure. A folder we cannot
    /// find a launch target in is still the user's game, and the field they fill is the real path.
    /// </summary>
    [Fact]
    public async Task AGameWithNoExecutableWeRecogniseIsStillListed()
    {
        string gamePath = Path.Combine(_tempDir, "OpaqueGame");
        Directory.CreateDirectory(gamePath);
        File.WriteAllBytes(Path.Combine(gamePath, "data.pak"), new byte[1024]);

        var scanner = Substitute.For<IGameScanner>();
        scanner.Scan(Arg.Any<CancellationToken>()).Returns(new[] {
            new GameInstallationInfo("Opaque Game", "", gamePath, "Test")
        });

        var service = new GameDiscoveryService(_supportService, new[] { scanner });
        var results = await service.ScanAsync();

        Assert.Single(results);
        Assert.Equal("Opaque Game", results[0].DisplayName);
        Assert.Equal("", results[0].ExecutablePath);
    }

    /// <summary>Two folders with nothing to offer are two games, not one.</summary>
    [Fact]
    public async Task GamesWithoutExecutablesDoNotCollapseIntoEachOther()
    {
        var scanner = Substitute.For<IGameScanner>();
        var infos = new List<GameInstallationInfo>();
        foreach (var name in new[] { "First", "Second" })
        {
            string path = Path.Combine(_tempDir, name);
            Directory.CreateDirectory(path);
            infos.Add(new GameInstallationInfo(name, "", path, "Test"));
        }
        scanner.Scan(Arg.Any<CancellationToken>()).Returns(infos);

        var service = new GameDiscoveryService(_supportService, new[] { scanner });
        var results = await service.ScanAsync();

        Assert.Equal(2, results.Count);
    }

    /// <summary>
    /// Unreal keeps the executable in <c>Binaries/Win64</c>, and the top-level folder holds nothing
    /// but the launcher shell.
    /// </summary>
    [Fact]
    public async Task AnExecutableNestedInSubfoldersIsFound()
    {
        string gamePath = Path.Combine(_tempDir, "NestedGame");
        string binaries = Path.Combine(gamePath, "Binaries", "Win64");
        Directory.CreateDirectory(binaries);
        string exe = Path.Combine(binaries, "NestedGame-Win64-Shipping.exe");
        File.WriteAllBytes(exe, new byte[1024 * 1024]);

        var scanner = Substitute.For<IGameScanner>();
        scanner.Scan(Arg.Any<CancellationToken>()).Returns(new[] {
            new GameInstallationInfo("NestedGame", "", gamePath, "Test")
        });

        var service = new GameDiscoveryService(_supportService, new[] { scanner });
        var results = await service.ScanAsync();

        Assert.Single(results);
        Assert.Equal(exe, results[0].ExecutablePath);
    }

    /// <summary>
    /// A native Linux game ships no <c>.exe</c> at all — Wasteland 3 launches
    /// <c>Wasteland 3.x86_64</c>, Blender launches <c>blender</c>. Looking only for the Windows
    /// extension made the detector blind to every one of them.
    /// </summary>
    [UnixFact("the execute bit is what marks a native binary")]
    public async Task ANativeBinaryIsFoundWhenThereIsNoExe()
    {
        string gamePath = Path.Combine(_tempDir, "NativeGame");
        Directory.CreateDirectory(gamePath);

        string binary = Path.Combine(gamePath, "Native Game.x86_64");
        File.WriteAllBytes(binary, new byte[1024 * 1024]);
        File.SetUnixFileMode(binary, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        string data = Path.Combine(gamePath, "UnityPlayer.so");
        File.WriteAllBytes(data, new byte[4 * 1024 * 1024]);
        File.SetUnixFileMode(data, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        var scanner = Substitute.For<IGameScanner>();
        scanner.Scan(Arg.Any<CancellationToken>()).Returns(new[] {
            new GameInstallationInfo("Native Game", "", gamePath, "Test")
        });

        var service = new GameDiscoveryService(_supportService, new[] { scanner });
        var results = await service.ScanAsync();

        Assert.Single(results);
        Assert.Equal(binary, results[0].ExecutablePath);
    }

    /// <summary>
    /// Size ranks the candidates and never removes one: with a launcher and a game binary side by
    /// side the bigger is the better guess, but a game whose only executable is small is still
    /// listed with it.
    /// </summary>
    [Fact]
    public async Task TheLargerExecutableIsPreferredWhenSeveralAreOffered()
    {
        string gamePath = Path.Combine(_tempDir, "SmallExeGame");
        Directory.CreateDirectory(gamePath);
        
        string launcherExe = Path.Combine(gamePath, "launcher.exe");
        File.WriteAllBytes(launcherExe, new byte[SmallEnoughToBeALauncher]);
        
        string realExe = Path.Combine(gamePath, "GameBinary.exe");
        File.WriteAllBytes(realExe, new byte[BigEnoughToBeTheGame]);

        var scanner = Substitute.For<IGameScanner>();
        scanner.Scan(Arg.Any<CancellationToken>()).Returns(new[] { 
            new GameInstallationInfo("My Game", "", gamePath, "Test") 
        });

        var service = new GameDiscoveryService(_supportService, new[] { scanner });
        var results = await service.ScanAsync();

        Assert.Single(results);
        Assert.Equal(realExe, results[0].ExecutablePath);
    }

    /// <summary>
    /// The other half of the rule above: size ranks, so when every candidate is below the threshold
    /// the ranking has nobody to prefer and all of them stay. A game whose executables are all small
    /// is still a game.
    /// </summary>
    [Fact]
    public async Task EveryCandidateBeingSmallDoesNotEmptyTheList()
    {
        string gamePath = Path.Combine(_tempDir, "TinyGame");
        Directory.CreateDirectory(gamePath);

        string onlyExe = Path.Combine(gamePath, "TinyGame.exe");
        File.WriteAllBytes(onlyExe, new byte[10 * 1024]);
        File.WriteAllBytes(Path.Combine(gamePath, "config.exe"), new byte[4 * 1024]);

        var scanner = Substitute.For<IGameScanner>();
        scanner.Scan(Arg.Any<CancellationToken>()).Returns(new[] {
            new GameInstallationInfo("Tiny Game", "", gamePath, "Test")
        });

        var service = new GameDiscoveryService(_supportService, new[] { scanner });
        var results = await service.ScanAsync();

        Assert.Single(results);
        Assert.Equal(onlyExe, results[0].ExecutablePath);
    }
}
