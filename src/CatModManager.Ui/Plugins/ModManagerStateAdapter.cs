using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>
/// Thin adapter over AppSessionState that satisfies IModManagerState for plugins.
/// Has no dependency on any ViewModel type.
/// </summary>
public class ModManagerStateAdapter : IModManagerState
{
    private readonly AppSessionState _state;

    public ModManagerStateAdapter(AppSessionState state) => _state = state;

    public IReadOnlyList<IModInfo> ActiveMods        => _state.ActiveMods;
    public IReadOnlyList<IModInfo> AllMods           => _state.AllMods;
    public IReadOnlyList<MountPoint> MountPoints     => _state.ReadMountPoints?.Invoke() ?? [];
    public string? DataFolderPath      => _state.DataFolderPath;
    public string? ModsFolderPath      => _state.ModsFolderPath;
    public string? DownloadsFolderPath => _state.DownloadsFolderPath;
    public string? GameExecutablePath  => _state.GameExecutablePath;
    public string? GameId              => _state.GameId;
    public string? NexusDomain         => _state.NexusDomain;
    public int     SteamAppId          => _state.SteamAppId;
    public string? WinePrefixPath      => _state.WinePrefixPath;
    public string? CurrentProfileName  => _state.CurrentProfileName;

    public event Action<string>? ProfileChanged { add => _state.ProfileChanged += value; remove => _state.ProfileChanged -= value; }

    public event Action<IModInfo, string>? ModInstalled
    {
        add    => _state.ModInstalled += value;
        remove => _state.ModInstalled -= value;
    }

    public void SetLoadOrder(IEnumerable<IModInfo> ordered) =>
        _state.SetLoadOrder(ordered);

    public Task RescanModsAsync() =>
        _state.RescanModsAction is { } rescan ? OnUiThread(async () => { await rescan(); return true; }) : Task.CompletedTask;

    public Task<bool> RemoveModsAsync(IReadOnlyList<IModInfo> mods) =>
        _state.RemoveModsAction is { } remove ? OnUiThread(() => remove(mods)) : Task.FromResult(false);

    private static Task<T> OnUiThread<T>(Func<Task<T>> run) =>
        Dispatcher.UIThread.CheckAccess() ? run() : Dispatcher.UIThread.InvokeAsync(run);

    public void ChangeTogether(Action change)
    {
        if (_state.ChangeTogetherAction is { } together) together(change);
        else change();
    }

    public void RequestInstallMod(string archivePath) =>
        _state.RequestInstall(archivePath);

    public void RequestInstallMod(string archivePath, FomodPreset? fomodPreset) =>
        _state.RequestInstall(archivePath, fomodPreset);

    public void SetInstallFolderHint(string? existingFolderPath) =>
        _state.SetInstallFolderHint(existingFolderPath);

    public void SetActiveDownloadCheck(Func<bool> check) =>
        _state.SetActiveDownloadCheck(check);

    public void SetModNameSuggester(Func<string, string?> suggest) =>
        _state.SetModNameSuggester(suggest);
}
