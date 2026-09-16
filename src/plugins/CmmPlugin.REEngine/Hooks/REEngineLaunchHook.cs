using System.IO;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CmmPlugin.REEngine.Services;

namespace CmmPlugin.REEngine.Hooks;

/// <summary>
/// Runs before and after game launch for RE Engine titles.
/// Warns the user when REFramework is absent so script-based mods won't work.
/// </summary>
public class REEngineLaunchHook : IGameLaunchHook
{
    private readonly IModManagerState _state;
    private readonly IPluginLogger    _log;

    public REEngineLaunchHook(IModManagerState state, IPluginLogger log)
    {
        _state = state;
        _log   = log;
    }

    public Task OnBeforeLaunchAsync(LaunchContext ctx)
    {
        var exe        = ctx.ExecutablePath ?? _state.GameExecutablePath;
        var gameFolder = _state.DataFolderPath ?? Path.GetDirectoryName(exe ?? "");

        var game = ReEngineDetector.Detect(exe, gameFolder);
        if (game == null) return Task.CompletedTask;

        var hasReFramework = ReEngineDetector.IsReFrameworkInstalled(gameFolder);
        var scriptCount   = ReEngineDetector.CountReFrameworkScripts(gameFolder);

        _log.Log($"[RE Engine] Launching {game.DisplayName}.");

        if (game.HasReFrameworkSupport == true && !hasReFramework)
            _log.Log("[RE Engine] WARNING: REFramework not detected — Lua script mods will not run.");
        else if (hasReFramework)
            _log.Log($"[RE Engine] REFramework detected ({ReEngineDetector.GetReFrameworkVersion(gameFolder)}), {scriptCount} autorun script(s).");

        return Task.CompletedTask;
    }

    public Task OnAfterExitAsync(LaunchContext ctx) => Task.CompletedTask;
}

