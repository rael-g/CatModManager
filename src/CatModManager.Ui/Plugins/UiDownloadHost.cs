using System.Threading.Tasks;
using Avalonia.Threading;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>What the download service asks of the running application.</summary>
public sealed class UiDownloadHost(AppSessionState session, ILogService log) : IDownloadHost
{
    public long? OpenGameId => session.ReadOpenGameId?.Invoke();

    public string? OpenPage(string url) => DesktopOpen.Try(url);

    public void Tell(string message)
    {
        log.Log(message);
        Dispatcher.UIThread.Post(() => session.ShowStatusAction?.Invoke(message));
    }

    public Task Install(InstallRequest request)
    {
        session.RequestInstall(request);
        return Task.CompletedTask;
    }
}
