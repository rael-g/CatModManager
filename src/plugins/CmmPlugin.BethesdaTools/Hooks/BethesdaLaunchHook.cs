using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Services;

namespace CmmPlugin.BethesdaTools.Hooks;

/// <summary>
/// What the engine has to be told before it starts, and nothing else.
///
/// The load order is not written here. It is the user's file — LOOT writes it too — and it is saved
/// when he presses Save in the PLUGINS tab, which is the only moment he asked for it.
/// </summary>
public class BethesdaLaunchHook : IGameLaunchHook
{
    private readonly IModManagerState     _state;
    private readonly BethesdaDetector     _detector;
    private readonly GamePathResolver     _paths;
    private readonly LooseFilesIniService _looseFiles;

    public BethesdaLaunchHook(IModManagerState state, BethesdaDetector detector,
                              GamePathResolver paths, LooseFilesIniService looseFiles)
    {
        _state      = state;
        _detector   = detector;
        _paths      = paths;
        _looseFiles = looseFiles;
    }

    public Task OnBeforeLaunchAsync(LaunchContext ctx)
    {
        string? exePath = ctx.ExecutablePath ?? _state.GameExecutablePath;

        var game = _detector.Detect(exePath, _state.DataFolderPath);
        if (game == null) return Task.CompletedTask;

        // Loose files are ignored by Starfield/FO4 without this, so the mounted Data folder is never
        // read at all.
        _looseFiles.Apply(game, _paths.GetMyGamesPath(game, exePath, _state.DataFolderPath, _state.SteamAppId, _state.WinePrefixPath));

        return Task.CompletedTask;
    }

    public Task OnAfterExitAsync(LaunchContext ctx) => Task.CompletedTask;
}
