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

    public ModManagerStateAdapter(AppSessionState state)
    {
        _state = state;
        _state.SessionChanged      += () => Raise(SessionChanged);
        _state.ModsChanged         += () => Raise(ModsChanged);
        _state.InspectedModChanged += () => Raise(InspectedModChanged);
        _state.ToolsChanged        += () => Raise(ToolsChanged);
    }

    private static void Raise(Action? changed)
    {
        if (changed is null) return;

        if (Dispatcher.UIThread.CheckAccess()) changed();
        else Dispatcher.UIThread.Post(changed);
    }

    public IModInfo? InspectedMod
    {
        get => _state.ReadInspectedMod?.Invoke();
        set => _state.InspectAction?.Invoke(value);
    }

    public IReadOnlyList<ManagedGame> Games    => _state.Games;
    public IReadOnlyList<GameProfile> Profiles => _state.Profiles;
    public bool                       IsMounted => _state.ReadIsMounted?.Invoke() ?? false;

    public event Action? SessionChanged;
    public event Action? ModsChanged;
    public event Action? InspectedModChanged;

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

    public void MoveMod(IModInfo mod, IModInfo onto) => _state.MoveModAction?.Invoke(mod, onto);

    public IDisposable HoldSaves() => _state.HoldSavesAction?.Invoke() ?? new Nothing();

    private sealed class Nothing : IDisposable { public void Dispose() { } }

    public Task RescanModsAsync() => OnUiThread(_state.RescanModsAction);

    public Task<bool> SwitchGameAsync(long gameId) =>
        _state.SwitchGameAction is { } open ? OnUiThread(() => open(gameId)) : Task.FromResult(false);

    public Task<bool> SwitchProfileAsync(long profileId) =>
        _state.SwitchProfileAction is { } open ? OnUiThread(() => open(profileId)) : Task.FromResult(false);

    public Task<bool> MountAsync() =>
        _state.MountAction is { } mount ? OnUiThread(mount) : Task.FromResult(false);

    public Task<bool> UnmountAsync() =>
        _state.UnmountAction is { } unmount ? OnUiThread(unmount) : Task.FromResult(false);

    public Task LaunchGameAsync() => OnUiThread(_state.LaunchAction);

    public Task InstallModAsync(string path) =>
        OnUiThread(_state.InstallModAction is { } install ? () => install(path) : null);

    public Task<bool> RemoveModsAsync(IReadOnlyList<IModInfo> mods) =>
        _state.RemoveModsAction is { } remove ? OnUiThread(() => remove(mods)) : Task.FromResult(false);

    private static Task OnUiThread(Func<Task>? run) =>
        run is null ? Task.CompletedTask : OnUiThread(async () => { await run(); return true; });

    private static Task<T> OnUiThread<T>(Func<Task<T>> run) =>
        Dispatcher.UIThread.CheckAccess() ? run() : Dispatcher.UIThread.InvokeAsync(run);

    public void SetPinned(IModInfo mod, bool pinned) => _state.SetPinnedAction?.Invoke(mod, pinned);

    public Task<IReadOnlyList<ModConflict>> GetConflictsAsync(IModInfo mod) =>
        _state.ReadConflicts is { } read
            ? OnUiThread(() => read(mod))
            : Task.FromResult<IReadOnlyList<ModConflict>>([]);

    public Task<bool> PromoteCaptureAsync(IModInfo captures, string path) =>
        _state.PromoteCaptureAction is { } promote ? OnUiThread(() => promote(captures, path)) : Task.FromResult(false);

    public Task<bool> ReturnCaptureAsync(IModInfo captures, string path) =>
        _state.ReturnCaptureAction is { } giveBack ? OnUiThread(() => giveBack(captures, path)) : Task.FromResult(false);

    public void ShowStatus(string message) => Raise(() => _state.ShowStatusAction?.Invoke(message));

    public event Action<LogLine>? Logged { add => _state.Logged += value; remove => _state.Logged -= value; }

    public string? LogFilePath => _state.ReadLogFilePath?.Invoke();

    public IReadOnlyList<IExternalTool> Tools      => _state.ReadTools?.Invoke() ?? [];
    public string                       ToolStatus => _state.ReadToolStatus?.Invoke() ?? "";

    public event Action? ToolsChanged;

    public IExternalTool AddTool() =>
        _state.AddToolAction?.Invoke() ?? throw new InvalidOperationException("No session holds tools.");

    public void RemoveTool(IExternalTool tool) => _state.RemoveToolAction?.Invoke(tool);
    public void SaveTools()                    => _state.SaveToolsAction?.Invoke();

    public Task LaunchToolAsync(IExternalTool tool) =>
        OnUiThread(_state.LaunchToolAction is { } launch ? () => launch(tool) : null);

    public void ChangeTogether(Action change)
    {
        if (_state.ChangeTogetherAction is { } together) together(change);
        else change();
    }

    public void RequestInstallMod(string archivePath) =>
        _state.RequestInstall(archivePath);

    public void RequestInstallMod(string archivePath, FomodPreset? fomodPreset) =>
        _state.RequestInstall(archivePath, fomodPreset);

    public void RequestInstallMod(InstallRequest request) =>
        _state.RequestInstall(request);

    public void SetInstallFolderHint(string? existingFolderPath) =>
        _state.SetInstallFolderHint(existingFolderPath);

    public void SetActiveDownloadCheck(Func<bool> check) =>
        _state.SetActiveDownloadCheck(check);

    public void SetModNameSuggester(Func<string, string?> suggest) =>
        _state.SetModNameSuggester(suggest);
}
