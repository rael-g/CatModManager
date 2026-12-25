using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CatModManager.Tests.Support;
using Xunit;
using NSubstitute;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Core.Services;

public class PlatformScannerTests
{
    /// <summary>
    /// A Steam root the scanner will actually probe on the current OS, so these tests exercise the
    /// real candidate list instead of hardcoding a Windows path that can never match on Linux.
    /// </summary>
    private static string SteamRoot => OperatingSystem.IsWindows()
        ? "C:\\Steam"
        : System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "Steam");

    private static string P(params string[] parts) => System.IO.Path.Combine(parts);

    [Fact]
    public void SteamScanner_Detects_Games_From_ACF()
    {
        var fileService = Substitute.For<IFileService>();
        var registry = Substitute.For<IRegistryService>();

        registry.GetCurrentUserValue(Arg.Any<string>(), "SteamPath").Returns(SteamRoot);
        fileService.DirectoryExists(P(SteamRoot, "steamapps")).Returns(true);
        fileService.GetFiles(P(SteamRoot, "steamapps"), "appmanifest_*.acf")
            .Returns(new[] { P(SteamRoot, "steamapps", "appmanifest_123.acf") });

        fileService.ReadAllText(P(SteamRoot, "steamapps", "appmanifest_123.acf")).Returns(@"
""AppState""
{
    ""appid"" ""123""
    ""name"" ""Test Game""
    ""installdir"" ""TestGame""
    ""StateFlags"" ""4""
    ""SizeOnDisk"" ""100000000""
}");

        var scanner = new SteamScanner(fileService, registry);
        var results = scanner.Scan(CancellationToken.None).ToList();

        Assert.Single(results);
        Assert.Equal("Test Game", results[0].Name);
        Assert.Equal(123u, results[0].AppId);
    }

    /// <summary>
    /// Proton and the Steam Linux Runtimes install beside the games and are not games. Steam marks
    /// each one with the <c>toolmanifest.vdf</c> it requires of a compatibility tool, so a Proton
    /// released after this test was written is excluded without anyone updating a list.
    /// </summary>
    [Fact]
    public void SteamScanner_SkipsCompatibilityTools()
    {
        var fileService = Substitute.For<IFileService>();
        var registry = Substitute.For<IRegistryService>();

        registry.GetCurrentUserValue(Arg.Any<string>(), "SteamPath").Returns(SteamRoot);
        fileService.DirectoryExists(P(SteamRoot, "steamapps")).Returns(true);
        fileService.GetFiles(P(SteamRoot, "steamapps"), "appmanifest_*.acf")
            .Returns(new[]
            {
                P(SteamRoot, "steamapps", "appmanifest_4628710.acf"),
                P(SteamRoot, "steamapps", "appmanifest_365670.acf"),
            });

        fileService.ReadAllText(P(SteamRoot, "steamapps", "appmanifest_4628710.acf")).Returns(@"
""AppState""
{
    ""appid"" ""4628710""
    ""name"" ""Proton 11.0""
    ""installdir"" ""Proton 11.0""
    ""StateFlags"" ""4""
}");
        fileService.ReadAllText(P(SteamRoot, "steamapps", "appmanifest_365670.acf")).Returns(@"
""AppState""
{
    ""appid"" ""365670""
    ""name"" ""Blender""
    ""installdir"" ""Blender""
    ""StateFlags"" ""4""
}");
        fileService.FileExists(P(SteamRoot, "steamapps", "common", "Proton 11.0", "toolmanifest.vdf"))
            .Returns(true);

        var results = new SteamScanner(fileService, registry).Scan(CancellationToken.None).ToList();

        Assert.Single(results);
        Assert.Equal("Blender", results[0].Name);
    }

    /// <summary>
    /// The shared redistributables carry no tool manifest and are excluded by the one fixed app id
    /// Steam has always given them.
    /// </summary>
    [Fact]
    public void SteamScanner_SkipsSteamworksCommonRedistributables()
    {
        var fileService = Substitute.For<IFileService>();
        var registry = Substitute.For<IRegistryService>();

        registry.GetCurrentUserValue(Arg.Any<string>(), "SteamPath").Returns(SteamRoot);
        fileService.DirectoryExists(P(SteamRoot, "steamapps")).Returns(true);
        fileService.GetFiles(P(SteamRoot, "steamapps"), "appmanifest_*.acf")
            .Returns(new[] { P(SteamRoot, "steamapps", "appmanifest_228980.acf") });

        fileService.ReadAllText(P(SteamRoot, "steamapps", "appmanifest_228980.acf")).Returns(@"
""AppState""
{
    ""appid"" ""228980""
    ""name"" ""Steamworks Common Redistributables""
    ""installdir"" ""Steamworks Shared""
    ""StateFlags"" ""4""
}");

        var results = new SteamScanner(fileService, registry).Scan(CancellationToken.None).ToList();

        Assert.Empty(results);
    }

    /// <summary>
    /// A library registered by a Steam client we cannot reach — one inside a container, one
    /// belonging to another user — is invisible no matter how ordinary its path looks. The user
    /// naming the folder is the way in, and from there it is read like any other library.
    /// </summary>
    [Fact]
    public void SteamScanner_ReadsALibraryTheUserDeclared()
    {
        var fileService = Substitute.For<IFileService>();
        var registry = Substitute.For<IRegistryService>();
        var config = new MockConfigService();

        string declared = System.IO.Path.GetFullPath(P("/mnt", "games", "SteamLibraryGreen"));
        config.Current.GameSearchFolders.Add(declared.Replace(System.IO.Path.DirectorySeparatorChar, '/'));

        registry.GetCurrentUserValue(Arg.Any<string>(), Arg.Any<string>()).Returns((string?)null);
        fileService.DirectoryExists(P(declared, "steamapps")).Returns(true);
        fileService.GetFiles(P(declared, "steamapps"), "appmanifest_*.acf")
            .Returns(new[] { P(declared, "steamapps", "appmanifest_1634080.acf") });
        fileService.ReadAllText(P(declared, "steamapps", "appmanifest_1634080.acf")).Returns(@"
""AppState""
{
    ""appid"" ""1634080""
    ""name"" ""Nocturnal""
    ""installdir"" ""Nocturnal""
    ""StateFlags"" ""4""
}");

        var results = new SteamScanner(fileService, registry, config).Scan(CancellationToken.None).ToList();

        Assert.Single(results);
        Assert.Equal("Nocturnal", results[0].Name);
        Assert.Equal(P(declared, "steamapps", "common", "Nocturnal"), results[0].InstallDir);
    }

    /// <summary>
    /// A folder of games no store knows about: every subfolder is a game, because the user said so.
    /// </summary>
    [Fact]
    public void DeclaredFolderScanner_ReportsEachSubfolderAsAGame()
    {
        var fileService = Substitute.For<IFileService>();
        var config = new MockConfigService();

        string declared = P("/mnt", "games", "loose");
        config.Current.GameSearchFolders.Add(declared);

        fileService.DirectoryExists(declared).Returns(true);
        fileService.GetDirectories(declared).Returns(new[] { P(declared, "Some Game"), P(declared, "Another") });

        var results = new DeclaredFolderScanner(fileService, config).Scan(CancellationToken.None).ToList();

        Assert.Equal(2, results.Count);
        Assert.Contains(results, r => r.Name == "Some Game" && r.StoreName == "Folder");
        Assert.Contains(results, r => r.Name == "Another");
    }

    /// <summary>
    /// A declared Steam library belongs to <see cref="SteamScanner"/>, which knows the real names.
    /// Reporting its <c>steamapps</c> folder as a game would be the same library listed twice, once
    /// wrongly.
    /// </summary>
    [Fact]
    public void DeclaredFolderScanner_LeavesSteamLibrariesToTheSteamScanner()
    {
        var fileService = Substitute.For<IFileService>();
        var config = new MockConfigService();

        string declared = P("/mnt", "games", "SteamLibraryGreen");
        config.Current.GameSearchFolders.Add(declared);

        fileService.DirectoryExists(declared).Returns(true);
        fileService.DirectoryExists(P(declared, "steamapps")).Returns(true);

        var results = new DeclaredFolderScanner(fileService, config).Scan(CancellationToken.None).ToList();

        Assert.Empty(results);
    }

    [UnixFact("looks for the Steam root in the known Linux locations")]
    public void SteamScanner_ScansLinuxSteamRoots_WithoutRegistry()
    {

        var fileService = Substitute.For<IFileService>();
        var registry = Substitute.For<IRegistryService>();

        registry.GetCurrentUserValue(Arg.Any<string>(), Arg.Any<string>()).Returns((string?)null);

        string root = P(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".local", "share", "Steam");

        fileService.DirectoryExists(P(root, "steamapps")).Returns(true);
        fileService.GetFiles(P(root, "steamapps"), "appmanifest_*.acf")
            .Returns(new[] { P(root, "steamapps", "appmanifest_1716740.acf") });
        fileService.ReadAllText(P(root, "steamapps", "appmanifest_1716740.acf")).Returns(@"
""AppState""
{
    ""appid"" ""1716740""
    ""name"" ""Starfield""
    ""installdir"" ""Starfield""
    ""StateFlags"" ""4""
    ""SizeOnDisk"" ""100000000000""
}");

        var results = new SteamScanner(fileService, registry).Scan(CancellationToken.None).ToList();

        Assert.Single(results);
        Assert.Equal("Starfield", results[0].Name);
        Assert.Equal(1716740u, results[0].AppId);
        Assert.Equal(P(root, "steamapps", "common", "Starfield"), results[0].InstallDir);
    }

    [UnixFact("~/.steam/steam is a symlink on Linux")]
    public void SteamScanner_ReportsALinkedLibraryOnce()
    {
        var fileService = Substitute.For<IFileService>();
        var registry = Substitute.For<IRegistryService>();

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        fileService.ResolveLinkTarget(P(home, ".steam", "steam")).Returns(SteamRoot + "/");
        fileService.DirectoryExists(P(SteamRoot, "steamapps")).Returns(true);
        fileService.GetFiles(P(SteamRoot, "steamapps"), "appmanifest_*.acf")
            .Returns(new[] { P(SteamRoot, "steamapps", "appmanifest_123.acf") });
        fileService.ReadAllText(P(SteamRoot, "steamapps", "appmanifest_123.acf"))
            .Returns("\"appid\" \"123\" \"installdir\" \"TestGame\"");

        var results = new SteamScanner(fileService, registry).Scan(CancellationToken.None).ToList();

        Assert.Single(results);
    }

    [WindowsFact("GOG Galaxy records installs in the Windows registry")]
    public void GogScanner_Detects_Games_From_Registry()
    {

        var fileService = Substitute.For<IFileService>();
        var registry = Substitute.For<IRegistryService>();

        string gogKey = @"SOFTWARE\WOW6432Node\GOG.com\Games";
        registry.GetLocalMachineSubKeys(gogKey).Returns(new[] { "12345" });
        registry.GetLocalMachineSubKeyValue(gogKey, "12345", "exe").Returns("game.exe");
        registry.GetLocalMachineSubKeyValue(gogKey, "12345", "path").Returns("C:\\GOG\\Game");
        registry.GetLocalMachineSubKeyValue(gogKey, "12345", "gameName").Returns("GOG Game");

        fileService.DirectoryExists("C:\\GOG\\Game").Returns(true);

        var scanner = new GogScanner(registry, fileService);
        var results = scanner.Scan(CancellationToken.None).ToList();

        Assert.Single(results);
        Assert.Equal("GOG Game", results[0].Name);
        Assert.Equal("C:\\GOG\\Game", results[0].InstallDir);
    }

    [Fact]
    public void EpicScanner_Detects_Games_From_Manifests()
    {
        var fileService = Substitute.For<IFileService>();
        
        fileService.DirectoryExists(Arg.Any<string>()).Returns(true);
        fileService.GetFiles(Arg.Any<string>(), "*.item").Returns(new[] { "manifest.item" });
        
        fileService.ReadAllText("manifest.item").Returns(@"{
            ""InstallLocation"": ""C:\\Epic\\Game"",
            ""LaunchExecutable"": ""game.exe"",
            ""DisplayName"": ""Epic Game""
        }");

        var scanner = new EpicScanner(fileService);
        var results = scanner.Scan(CancellationToken.None).ToList();

        Assert.Single(results);
        Assert.Equal("Epic Game", results[0].Name);
        Assert.Equal("C:\\Epic\\Game", results[0].InstallDir);
    }
}
