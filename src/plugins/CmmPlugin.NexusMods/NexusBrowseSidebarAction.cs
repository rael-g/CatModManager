using System;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Theme;

namespace CmmPlugin.NexusMods;

public class NexusBrowseSidebarAction : ISidebarAction
{
    private readonly NexusApiService      _api;
    private readonly IModManagerState     _state;
    private readonly NexusDownloadService? _downloadService;
    private readonly Func<string>?        _getDownloadsFolder;

    public string Label => "BROWSE NEXUS";
    public string Icon  => "⬡";

    public NexusBrowseSidebarAction(
        NexusApiService api,
        IModManagerState state,
        NexusDownloadService? downloadService = null,
        Func<string>? getDownloadsFolder = null)
    {
        _api                = api;
        _state              = state;
        _downloadService    = downloadService;
        _getDownloadsFolder = getDownloadsFolder;
    }

    public Task ExecuteAsync()
    {
        var gameDomain = _api.GetDomainOverride(_state.GameId)
                      ?? _state.NexusDomain
                      ?? _state.GameId
                      ?? string.Empty;

        var mainWindow = CmmWindow.Main;

        var window = new NexusBrowseWindow(
            _api, gameDomain, _downloadService, _getDownloadsFolder, _state.GameId);
        if (mainWindow != null)
            window.Show(mainWindow);
        else
            window.Show();

        return Task.CompletedTask;
    }
}
