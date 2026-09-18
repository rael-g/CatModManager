using System.Collections.Generic;
using System.Threading;

namespace CatModManager.Core.Services.GameDiscovery;

/// <summary>
/// Interface for platform-specific game discovery (Steam, GOG, Epic, etc.).
/// </summary>
public interface IGameScanner
{
    IEnumerable<GameInstallationInfo> Scan(CancellationToken ct);
}

/// <param name="WinePrefix">
/// Where the store says this game runs, when it says. Only a launcher that keeps a prefix per game
/// knows this; everywhere else it is null and the prefix is worked out from the game folder.
/// </param>
public record GameInstallationInfo(string Name, string ExePath, string InstallDir, string StoreName,
                                   string? WinePrefix = null, uint? AppId = null);
