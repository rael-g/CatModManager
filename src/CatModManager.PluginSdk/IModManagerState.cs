using System;
using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>Read-only snapshot of the current CMM session state, available to all plugins.</summary>
public interface IModManagerState
{
    IReadOnlyList<IModInfo> ActiveMods          { get; }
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

    /// <summary>Raised on the UI thread when the active profile changes.</summary>
    event Action<string>? ProfileChanged;

    /// <summary>Raised after a mod is successfully installed. Arguments: installed mod, source archive path.</summary>
    event Action<IModInfo, string>? ModInstalled;

    /// <summary>Requests CMM to install the given archive as a mod.</summary>
    void RequestInstallMod(string archivePath);

    /// <summary>
    /// Requests CMM to install the given archive as a mod, supplying pre-selected FOMOD choices
    /// so the installer can auto-apply them without showing the wizard UI.
    /// </summary>
    void RequestInstallMod(string archivePath, FomodPreset? fomodPreset);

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

