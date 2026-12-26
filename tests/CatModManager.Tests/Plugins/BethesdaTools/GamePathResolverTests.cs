using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Tests.Support;
using Xunit;
using NSubstitute;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Models;
using CmmPlugin.BethesdaTools.Services;

namespace CatModManager.Tests.Plugins.BethesdaTools;

/// <summary>
/// Regression tests for the bug that made the PLUGINS tab useless on Linux: the plugin used
/// %LOCALAPPDATA%, which resolves to ~/.local/share there, so plugins.txt was read and written at a
/// path no Proton-hosted game ever looks at.
/// </summary>
public class GamePathResolverTests
{
    private readonly IPluginLogger _log = Substitute.For<IPluginLogger>();
    private readonly FakeTree _tree = new();
    private readonly GamePathResolver _resolver;

    private static readonly BethesdaGame Starfield =
        new("Starfield", UsesStarFormat: true, MyGamesFolder: "Starfield");

    private const string ExePath =
        "/home/u/.steam/steam/steamapps/common/Starfield/Starfield.exe";
    private const int SteamAppId = 1716740;
    private const string Prefix =
        "/home/u/.steam/steam/steamapps/compatdata/1716740/pfx";

    public GamePathResolverTests()
    {
        _resolver = new GamePathResolver(_tree, _log);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void GetPluginsTextPath_FindsFileInsideProtonPrefix()
    {
        _tree.AddFile($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/Plugins.txt");

        var result = _resolver.GetPluginsTextPath(Starfield, ExePath);

        Assert.Equal($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/Plugins.txt", result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void GetPluginsTextPath_MatchesExistingFileCaseInsensitively()
    {
        _tree.AddFile($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/plugins.txt");

        var result = _resolver.GetPluginsTextPath(Starfield, ExePath);

        Assert.Equal($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/plugins.txt", result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void GetPluginsTextPath_ReturnsCreatablePath_WhenFileDoesNotExistYet()
    {
        _tree.AddDirectory($"{Prefix}/drive_c/users/steamuser/AppData/Local");

        var result = _resolver.GetPluginsTextPath(Starfield, ExePath);

        Assert.Equal($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/Plugins.txt", result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void GetPluginsTextPath_ProbesEveryCompatdataPrefix()
    {
        _tree.AddDirectory("/home/u/.steam/steam/steamapps/compatdata/228980/pfx/drive_c/users/steamuser");
        _tree.AddFile($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/Plugins.txt");

        var result = _resolver.GetPluginsTextPath(Starfield, ExePath);

        Assert.StartsWith(Prefix, result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void GetPluginsTextPath_ReturnsNull_WhenNoPrefixExists()
    {
        _tree.AddDirectory("/home/u/.steam/steam/steamapps/common/Starfield");

        var result = _resolver.GetPluginsTextPath(Starfield, ExePath);

        Assert.Null(result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void GetMyGamesPath_ResolvesDocumentsInsidePrefix()
    {
        _tree.AddDirectory($"{Prefix}/drive_c/users/steamuser/Documents/My Games/Starfield");

        var result = _resolver.GetMyGamesPath(Starfield, ExePath);

        Assert.Equal($"{Prefix}/drive_c/users/steamuser/Documents/My Games/Starfield", result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void GetUserDirectory_FallsBackToNonSteamUser_ForPlainWinePrefixes()
    {
        _tree.AddFile($"{Prefix}/drive_c/users/raelg/AppData/Local/Starfield/Plugins.txt");
        _tree.AddDirectory($"{Prefix}/drive_c/users/Public");

        var result = _resolver.GetPluginsTextPath(Starfield, ExePath);

        Assert.Equal($"{Prefix}/drive_c/users/raelg/AppData/Local/Starfield/Plugins.txt", result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void AFirstRunWritesIntoTheGamesOwnPrefix_NotTheFirstOneOnDisk()
    {
        _tree.AddDirectory("/home/u/.steam/steam/steamapps/compatdata/489830/pfx/drive_c/users/steamuser");
        _tree.AddDirectory($"{Prefix}/drive_c/users/steamuser");

        var result = _resolver.GetPluginsTextPath(Starfield, ExePath, null, SteamAppId);

        Assert.Equal($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/Plugins.txt", result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void AGameWithNoSteamAppIdStillFindsThePrefixHoldingItsFiles()
    {
        _tree.AddFile($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/Plugins.txt");
        _tree.AddDirectory("/home/u/.steam/steam/steamapps/compatdata/489830/pfx/drive_c/users/steamuser");

        var result = _resolver.GetPluginsTextPath(Starfield, ExePath, null, steamAppId: 0);

        Assert.Equal($"{Prefix}/drive_c/users/steamuser/AppData/Local/Starfield/Plugins.txt", result);
    }

    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void AManualPrefixIsUsedEvenWhenNothingWouldHaveBeenDetected()
    {
        _tree.AddDirectory("/opt/games/Starfield");
        _tree.AddFile("/home/u/prefixes/sf/drive_c/users/raelg/AppData/Local/Starfield/Plugins.txt");

        var result = _resolver.GetPluginsTextPath(
            Starfield, "/opt/games/Starfield/Starfield.exe",
            winePrefixPath: "/home/u/prefixes/sf");

        Assert.Equal("/home/u/prefixes/sf/drive_c/users/raelg/AppData/Local/Starfield/Plugins.txt", result);
    }

    /// <summary>
    /// The dialog shows the user directory it settled on, so that is the path the user has in front
    /// of them to paste back. Naming it must mean the same as naming the prefix above it.
    /// </summary>
    [UnixFact("Windows keeps these in the user profile, with no prefix.")]
    public void AManualPrefixMayNameTheUserFolderInsteadOfThePrefix()
    {
        _tree.AddDirectory("/opt/games/Starfield");
        _tree.AddFile("/home/u/prefixes/sf/drive_c/users/raelg/AppData/Local/Starfield/Plugins.txt");

        var result = _resolver.GetPluginsTextPath(
            Starfield, "/opt/games/Starfield/Starfield.exe",
            winePrefixPath: "/home/u/prefixes/sf/drive_c/users/raelg");

        Assert.Equal("/home/u/prefixes/sf/drive_c/users/raelg/AppData/Local/Starfield/Plugins.txt", result);
    }

    /// <summary>Minimal in-memory filesystem; only the members GamePathResolver touches do anything.</summary>
    private sealed class FakeTree : IFileService
    {
        private readonly HashSet<string> _files = new(StringComparer.Ordinal);
        private readonly HashSet<string> _dirs = new(StringComparer.Ordinal);

        public void AddFile(string path)
        {
            _files.Add(path);
            AddDirectory(Path.GetDirectoryName(path)!);
        }

        public void AddDirectory(string path)
        {
            while (!string.IsNullOrEmpty(path) && path != "/")
            {
                _dirs.Add(path);
                path = Path.GetDirectoryName(path)!;
            }
        }

        public bool FileExists(string path) => _files.Contains(path);
        public bool DirectoryExists(string path) => _dirs.Contains(path);

        public string[] GetDirectories(string path) =>
            _dirs.Where(d => Path.GetDirectoryName(d) == path).ToArray();

        public string[] GetFiles(string path, string searchPattern, bool recursive = false) =>
            _files.Where(f => Path.GetDirectoryName(f) == path).ToArray();

        public void CreateDirectory(string path) => AddDirectory(path);
        public string? ResolveLinkTarget(string path) => null;
        public void CopyFile(string s, string d, bool o) => throw new NotSupportedException();
        public void CopyDirectory(string s, string d) => throw new NotSupportedException();
        public void DeleteFile(string path) => throw new NotSupportedException();
        public void DeleteDirectory(string path, bool r) => throw new NotSupportedException();
        public void MoveDirectory(string f, string t) => throw new NotSupportedException();
        public string ReadAllText(string path) => throw new NotSupportedException();
        public void WriteAllText(string path, string c) => throw new NotSupportedException();
        public string[] ReadAllLines(string path) => throw new NotSupportedException();
        public void WriteAllLines(string path, string[] c) => throw new NotSupportedException();
    }
}
