using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>The current CMM session as a plugin sees it, and what it may ask CMM to change.</summary>
public interface IModManagerState
{
    IReadOnlyList<IModInfo> ActiveMods          { get; }

    /// <summary>
    /// Every installed mod in load order, highest priority first, including the disabled ones —
    /// which <see cref="ActiveMods"/> leaves out and a sorter still has to be able to reach.
    /// </summary>
    IReadOnlyList<IModInfo> AllMods             { get; }

    /// <summary>
    /// Where mods can be deployed in the active game. The first is where a mod goes unless it names
    /// another.
    /// </summary>
    IReadOnlyList<MountPoint> MountPoints       { get; }
    string?                 DataFolderPath      { get; }
    string?                 ModsFolderPath      { get; }
    string?                 DownloadsFolderPath { get; }
    string?                 GameExecutablePath  { get; }
    string?                 GameId              { get; }

    /// <summary>
    /// Steam application id of the active game, or 0 when it has none — a manually added game, or
    /// one installed outside Steam. Non-zero, it names the Proton prefix directly
    /// (<c>steamapps/compatdata/&lt;id&gt;/pfx</c>) instead of leaving a plugin to probe every prefix
    /// on the disk and guess.
    /// </summary>
    int                     SteamAppId          { get; }

    /// <summary>
    /// The Wine/Proton prefix the user named for the active game, or null when they named none and
    /// detection decides. Set, it is the only prefix — see <see cref="WinePrefixes"/>.
    /// </summary>
    string?                 WinePrefixPath      { get; }

    /// <summary>Nexus Mods game domain (e.g. "skyrimspecialedition"). Used by the NexusMods plugin for Browse.</summary>
    string?                 NexusDomain         { get; }
    string?                 CurrentProfileName  { get; }

    /// <summary>
    /// Raised on the UI thread when <see cref="AllMods"/>, its order, or a mod in it may have changed.
    /// </summary>
    event Action? ModsChanged;

    /// <summary>
    /// The mod the inspector is showing, or null when it is showing none. Setting it shows that one,
    /// selecting it in the mod list when it is there. UI thread only.
    /// </summary>
    IModInfo?               InspectedMod        { get; set; }

    /// <summary>Raised on the UI thread when <see cref="InspectedMod"/> changes.</summary>
    event Action? InspectedModChanged;

    /// <summary>Moves a mod in or out of the pinned band. UI thread only.</summary>
    void SetPinned(IModInfo mod, bool pinned);

    /// <summary>
    /// The files of <paramref name="mod"/> that other mods dispute, empty when none are. The answer
    /// may change whenever <see cref="ModsChanged"/> is raised.
    /// </summary>
    Task<IReadOnlyList<ModConflict>> GetConflictsAsync(IModInfo mod);

    /// <summary>Turns a captured file or folder into a mod of its own.</summary>
    /// <param name="captures">A capture folder.</param>
    /// <param name="path">Relative to the capture folder.</param>
    /// <returns>Whether it was done. The status bar says why not.</returns>
    Task<bool> PromoteCaptureAsync(IModInfo captures, string path);

    /// <summary>
    /// Puts a captured file or folder back in the game folder and forgets the rule that captured it.
    /// </summary>
    /// <param name="captures">A capture folder.</param>
    /// <param name="path">Relative to the capture folder.</param>
    /// <returns>Whether it was done. The status bar says why not.</returns>
    Task<bool> ReturnCaptureAsync(IModInfo captures, string path);

    /// <summary>Writes to the status bar. Any thread.</summary>
    void ShowStatus(string message);

    /// <summary>
    /// Raised on the UI thread, once for each line logged after subscribing. Logging from a handler
    /// raises it again.
    /// </summary>
    event Action<LogLine>? Logged;

    /// <summary>Null when CMM is not logging to a file.</summary>
    string? LogFilePath { get; }

    /// <summary>The open game's tools, then the global ones. A snapshot.</summary>
    IReadOnlyList<IExternalTool> Tools { get; }

    /// <summary>Raised on the UI thread when <see cref="Tools"/> or <see cref="ToolStatus"/> changed.</summary>
    event Action? ToolsChanged;

    /// <summary>
    /// What the last launch has to say: that it is under way, or why it failed. Empty when nothing.
    /// </summary>
    string ToolStatus { get; }

    /// <summary>Adds an empty tool named "New tool", already saved. UI thread only.</summary>
    IExternalTool AddTool();

    /// <summary>Removes a tool and saves. UI thread only.</summary>
    void RemoveTool(IExternalTool tool);

    /// <summary>Saves the edits made to tools and clears <see cref="ToolStatus"/>. UI thread only.</summary>
    void SaveTools();

    /// <summary>
    /// Runs a tool, mounting first when it asks for that. Returns once it has started or failed;
    /// <see cref="ToolStatus"/> says why it failed.
    /// </summary>
    Task LaunchToolAsync(IExternalTool tool);

    /// <summary>The installations CMM manages.</summary>
    IReadOnlyList<ManagedGame> Games            { get; }

    /// <summary>The profiles of the open game.</summary>
    IReadOnlyList<GameProfile> Profiles         { get; }

    /// <summary>Whether the open game and profile are deployed.</summary>
    bool                    IsMounted           { get; }

    /// <summary>
    /// Raised on the UI thread when <see cref="Games"/>, <see cref="Profiles"/> or
    /// <see cref="IsMounted"/> may have changed.
    /// </summary>
    event Action? SessionChanged;

    /// <summary>Raised on the UI thread when the active profile changes.</summary>
    event Action<string>? ProfileChanged;

    /// <summary>Raised after a mod is successfully installed. Arguments: installed mod, source archive path.</summary>
    event Action<IModInfo, string>? ModInstalled;

    /// <summary>
    /// Puts the named mods in the given order, highest priority first.
    ///
    /// Only the positions those mods already occupy are refilled, so a plugin that sorts one kind of
    /// file reorders that kind and moves nothing else. A mod not named keeps its place; one that is
    /// named twice, or is no longer installed, is dropped from the sequence.
    ///
    /// The pinned band still wins: a mod cannot be ordered into or out of it this way.
    /// </summary>
    void SetLoadOrder(IEnumerable<IModInfo> ordered);

    /// <summary>
    /// Moves a mod to the place another one holds, shifting every mod in between, including any the
    /// screen is not showing. A mod cannot cross into or out of the pinned band: it stops at its
    /// edge. UI thread only.
    /// </summary>
    void MoveMod(IModInfo mod, IModInfo onto);

    /// <summary>
    /// Saves what changes until it is disposed once, at the end. For changes made over time, such as
    /// a drag; for a run of them made at once, use <see cref="ChangeTogether"/>. UI thread only.
    /// </summary>
    IDisposable HoldSaves();

    /// <summary>
    /// Runs <paramref name="change"/> with every mod it touches saved and redrawn once, when it
    /// returns. Without it, each property set on a mod saves the profile. UI thread only.
    /// </summary>
    void ChangeTogether(Action change);

    /// <summary>
    /// Re-reads the mods folder: picks up mods added by hand, and drops the ones whose folder is gone.
    /// </summary>
    Task RescanModsAsync();

    /// <summary>
    /// Uninstalls mods, deleting their folders, once the user confirms. CMM asks; a plugin does not
    /// have to, and cannot skip it. Capture folders are left alone: they go with their profile.
    /// </summary>
    /// <returns>Whether the mods were removed. False when the user declined.</returns>
    Task<bool> RemoveModsAsync(IReadOnlyList<IModInfo> mods);

    /// <summary>Opens another installation, and the last profile used with it.</summary>
    /// <returns>False when there is no such game.</returns>
    Task<bool> SwitchGameAsync(long gameId);

    /// <summary>Opens another profile of the open game.</summary>
    /// <returns>False when there is no such profile, or the user chose to stay.</returns>
    Task<bool> SwitchProfileAsync(long profileId);

    /// <summary>
    /// Deploys the open game and profile. It stays up until it is unmounted, even after a game
    /// launched on it closes. The status bar says why when it fails.
    /// </summary>
    /// <returns>Whether it is mounted.</returns>
    Task<bool> MountAsync();

    /// <summary>Takes the deployed mods back out. The status bar says why when it fails.</summary>
    /// <returns>Whether it is unmounted.</returns>
    Task<bool> UnmountAsync();

    /// <summary>
    /// Mounts if needed and runs the game, returning when it closes or is never seen running. The
    /// status bar follows along.
    /// </summary>
    Task LaunchGameAsync();

    /// <summary>
    /// Installs an archive or a folder as a mod, asking the user what it needs to. Returns once it
    /// is over.
    /// </summary>
    Task InstallModAsync(string path);

    /// <summary>Requests CMM to install the given archive as a mod.</summary>
    void RequestInstallMod(string archivePath);

    /// <summary>
    /// Requests CMM to install the given archive as a mod, supplying pre-selected FOMOD choices
    /// so the installer can auto-apply them without showing the wizard UI.
    /// </summary>
    void RequestInstallMod(string archivePath, FomodPreset? fomodPreset);

    /// <summary>Requests CMM to install what the request describes.</summary>
    void RequestInstallMod(InstallRequest request);

    /// <summary>
    /// Answers, for the next install, which folder it belongs in. A path means overwrite that mod;
    /// null means this is a new mod, however its name reads. Consumed (cleared) after use.
    ///
    /// Answering at all is what matters: without one, CMM falls back to matching the suggested name
    /// against the installed mods, and one Nexus page's main and optional files are spelled the same.
    /// A plugin that recognises the archive knows better and must say so either way.
    /// </summary>
    void SetInstallFolderHint(string? existingFolderPath);

    /// <summary>
    /// Registers a callback that returns true when there are active downloads in progress.
    /// Used by CMM to warn the user before switching profiles mid-download.
    /// </summary>
    void SetActiveDownloadCheck(Func<bool> check);

    /// <summary>
    /// Registers a name for archives the plugin knows about, asked before the install dialog opens
    /// and given the archive's path. Returning null leaves the file name standing.
    ///
    /// It is a suggestion: the user sees it in the dialog and can type over it, and what they type
    /// is what the mod is called.
    /// </summary>
    void SetModNameSuggester(Func<string, string?> suggest);
}

