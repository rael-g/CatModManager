using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services.Downloads;

/// <summary>What the download list needs from the application around it. Called from any thread.</summary>
public interface IDownloadHost
{
    long? OpenGameId { get; }

    /// <summary>Opens a page in the browser.</summary>
    /// <returns>What went wrong, or null.</returns>
    string? OpenPage(string url);

    void Tell(string message);

    Task Install(InstallRequest request);
}
