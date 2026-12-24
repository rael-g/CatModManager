using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <param name="FolderAnswered">
/// Whether <see cref="InstallRequest.FolderToUpdate"/> is an answer. When it is not, CMM looks for
/// the mod by name.
/// </param>
public sealed record PendingInstall(InstallRequest Request, bool FolderAnswered);

/// <summary>
/// Observable state bag that plugins read via IModManagerState.
/// Updated by MainWindowViewModel; decouples the adapter from ViewModel internals.
/// </summary>
public sealed class AppSessionState
{

    public IReadOnlyList<IModInfo> ActiveMods        { get; set; } = [];
    public IReadOnlyList<IModInfo> AllMods           { get; set; } = [];
    public string?                 DataFolderPath    { get; set; }
    public string?                 ModsFolderPath    { get; set; }
    public string?                 DownloadsFolderPath { get; set; }
    public string?                 GameExecutablePath { get; set; }
    public string?                 GameId            { get; set; }
    public string?                 NexusDomain       { get; set; }
    public int                     SteamAppId        { get; set; }
    public string?                 WinePrefixPath    { get; set; }
    public string?                 CurrentProfileName { get; set; }


    public event Action<string>?           ProfileChanged;
    public event Action<IModInfo, string>? ModInstalled;

    /// <summary>Wired by MainWindowViewModel to execute AddModCommand on the UI thread.</summary>
    public Action<PendingInstall>? RequestInstallModAction { get; set; }

    /// <summary>Wired by MainWindowViewModel to reorder the mod list on the UI thread.</summary>
    public Action<IEnumerable<IModInfo>>? SetLoadOrderAction { get; set; }

    /// <summary>Wired by MainWindowViewModel to put one mod in the place of another.</summary>
    public Action<IModInfo, IModInfo>? MoveModAction { get; set; }

    /// <summary>Wired by MainWindowViewModel to hold saving back until disposed.</summary>
    public Func<IDisposable>? HoldSavesAction { get; set; }

    /// <summary>Wired by MainWindowViewModel to read the open game's mount points.</summary>
    public Func<IReadOnlyList<MountPoint>>? ReadMountPoints { get; set; }

    /// <summary>The games and profiles as last listed. Replaced whole, never edited.</summary>
    public IReadOnlyList<ManagedGame> Games    { get; private set; } = [];
    public IReadOnlyList<GameProfile> Profiles { get; private set; } = [];

    /// <summary>Raised on whichever thread the change came from.</summary>
    public event Action? SessionChanged;

    public void NotifyLibraryChanged(IReadOnlyList<ManagedGame> games, IReadOnlyList<GameProfile> profiles)
    {
        if (Games.SequenceEqual(games) && Profiles.SequenceEqual(profiles)) return;

        Games    = games;
        Profiles = profiles;
        SessionChanged?.Invoke();
    }

    /// <inheritdoc cref="SessionChanged"/>
    public event Action? ModsChanged;

    /// <inheritdoc cref="SessionChanged"/>
    public event Action? InspectedModChanged;

    public void NotifyModsChanged()         => ModsChanged?.Invoke();
    public void NotifyInspectedModChanged() => InspectedModChanged?.Invoke();

    public Func<IModInfo?>?   ReadInspectedMod { get; set; }
    public Action<IModInfo?>? InspectAction    { get; set; }

    public void NotifyMountChanged() => SessionChanged?.Invoke();

    /// <summary>What MainWindowViewModel does when a plugin, or CMM's own UI, asks.</summary>
    public Func<bool>?             ReadIsMounted       { get; set; }
    public Func<long?>?            ReadOpenGameId      { get; set; }
    public Func<bool>?             ReadHasRunningDownloads { get; set; }
    public Func<Task>?             StopDownloads       { get; set; }
    public Func<long, Task<bool>>? SwitchGameAction    { get; set; }
    public Func<long, Task<bool>>? SwitchProfileAction { get; set; }
    public Func<Task<bool>>?       MountAction         { get; set; }
    public Func<Task<bool>>?       UnmountAction       { get; set; }
    public Func<Task>?             LaunchAction        { get; set; }
    public Func<string, Task>?     InstallModAction    { get; set; }

    /// <summary>Wired by MainWindowViewModel to re-read the mods folder.</summary>
    public Func<Task>? RescanModsAction { get; set; }

    /// <summary>Wired by MainWindowViewModel to confirm and uninstall mods.</summary>
    public Func<IReadOnlyList<IModInfo>, Task<bool>>? RemoveModsAction { get; set; }

    /// <summary>Wired by MainWindowViewModel to save and redraw once around a run of changes.</summary>
    public Action<Action>? ChangeTogetherAction { get; set; }

    /// <summary>What MainWindowViewModel does for the inspector's part of the contract.</summary>
    public Action<IModInfo, bool>?                             SetPinnedAction      { get; set; }
    public Func<IModInfo, Task<IReadOnlyList<ModConflict>>>?   ReadConflicts        { get; set; }
    public Func<IModInfo, string, Task<bool>>?                 PromoteCaptureAction { get; set; }
    public Func<IModInfo, string, Task<bool>>?                 ReturnCaptureAction  { get; set; }
    public Action<string>?                                     ShowStatusAction     { get; set; }
    public Func<string?>?                                      ReadLogFilePath      { get; set; }
    public Func<IReadOnlyList<IExternalTool>>?                 ReadTools            { get; set; }
    public Func<string>?                                       ReadToolStatus       { get; set; }
    public Func<IExternalTool>?                                AddToolAction        { get; set; }
    public Action<IExternalTool>?                              RemoveToolAction     { get; set; }
    public Action?                                             SaveToolsAction      { get; set; }
    public Func<IExternalTool, Task>?                          LaunchToolAction     { get; set; }

    /// <summary>Raised on whichever thread the line was handed over on.</summary>
    public event Action<LogLine>? Logged;

    /// <inheritdoc cref="SessionChanged"/>
    public event Action? ToolsChanged;

    public void NotifyLogged(LogLine line) => Logged?.Invoke(line);
    public void NotifyToolsChanged()       => ToolsChanged?.Invoke();

    internal void SetLoadOrder(IEnumerable<IModInfo> ordered) => SetLoadOrderAction?.Invoke(ordered);

    private bool _hasInstallFolderHint;
    private string? _pendingInstallFolderHint;

    /// <summary>
    /// A plugin's answer for where the next install belongs, or none when no plugin recognised it.
    /// The inner value is the folder to overwrite, and null inside an answer means "a new mod".
    /// Consumed after use.
    /// </summary>
    internal (bool Answered, string? Folder) ConsumeInstallFolderHint()
    {
        var answer = (_hasInstallFolderHint, _pendingInstallFolderHint);
        _hasInstallFolderHint = false;
        _pendingInstallFolderHint = null;
        return answer;
    }

    public void SetInstallFolderHint(string? existingFolderPath)
    {
        _hasInstallFolderHint = true;
        _pendingInstallFolderHint = existingFolderPath;
    }

    /// <summary>Registered by a plugin (NexusMods) to report whether downloads are active.</summary>
    public Func<bool>? CheckHasActiveDownloads { get; private set; }

    public void SetActiveDownloadCheck(Func<bool> check) => CheckHasActiveDownloads = check;

    /// <summary>
    /// Asked, before anything is installed, what an archive should be called. A null answer leaves
    /// the file name standing.
    ///
    /// Asked here rather than corrected in <see cref="ModInstalled"/>: by then the user has already
    /// named the mod in the install dialog, and overwriting that is the manager arguing with them.
    /// </summary>
    public Func<string, string?>? SuggestModName { get; private set; }

    public void SetModNameSuggester(Func<string, string?> suggest) => SuggestModName = suggest;


    public void NotifyProfileChanged(string name) => ProfileChanged?.Invoke(name);
    public void NotifyModInstalled(IModInfo mod, string sourcePath) => ModInstalled?.Invoke(mod, sourcePath);

    internal void RequestInstall(string archivePath, FomodPreset? preset = null)
    {
        var (answered, folder) = ConsumeInstallFolderHint();
        RequestInstallModAction?.Invoke(new PendingInstall(
            new InstallRequest(archivePath) { FomodPreset = preset, FolderToUpdate = folder }, answered));
    }

    internal void RequestInstall(InstallRequest request) =>
        RequestInstallModAction?.Invoke(new PendingInstall(request, FolderAnswered: true));

    /// <summary>What the download list knows about an archive installed by hand, or null.</summary>
    public Func<string, InstallRequest?>? DescribeDownload { get; set; }


}
