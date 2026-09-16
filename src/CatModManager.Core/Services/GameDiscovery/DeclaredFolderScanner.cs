using System.Collections.Generic;
using System.IO;
using System.Threading;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services.GameDiscovery;

/// <summary>
/// Reads the folders the user pointed at, treating each subfolder as a game. No store is asked and
/// nothing is verified: the user saying the games are here is the whole of the evidence.
/// </summary>
/// <remarks>
/// A declared folder holding <c>steamapps</c> is a Steam library and belongs to
/// <see cref="SteamScanner"/>, which reads its manifests and gets the real names. This scanner
/// steps aside for those rather than reporting <c>steamapps</c> as a game.
/// </remarks>
public class DeclaredFolderScanner : IGameScanner
{
    private readonly IFileService _fileService;
    private readonly IConfigService _configService;

    public DeclaredFolderScanner(IFileService fileService, IConfigService configService)
    {
        _fileService = fileService;
        _configService = configService;
    }

    public string StoreName => "Folder";

    public IEnumerable<GameInstallationInfo> Scan(CancellationToken ct)
    {
        var results = new List<GameInstallationInfo>();

        foreach (var declared in _configService.Current.GameSearchFolders)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(declared)) continue;
            if (!_fileService.DirectoryExists(declared)) continue;
            if (_fileService.DirectoryExists(Path.Combine(declared, "steamapps"))) continue;

            foreach (var folder in _fileService.GetDirectories(declared))
            {
                ct.ThrowIfCancellationRequested();
                results.Add(new GameInstallationInfo(
                    Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)),
                    string.Empty, folder, StoreName));
            }
        }

        return results;
    }
}
