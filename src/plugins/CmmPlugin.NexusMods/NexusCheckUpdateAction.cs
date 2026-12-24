using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CatModManager.PluginSdk;
using CatModManager.Theme;

namespace CmmPlugin.NexusMods;

/// <summary>
/// Mod action: checks the installed file against the latest on Nexus.
/// Shows a dialog with version info and a Download button if an update is available.
/// </summary>
internal sealed class NexusCheckUpdateAction : IModAction
{
    private readonly NexusInstalled          _installed;
    private readonly NexusApiService         _api;
    private readonly IPluginLogger           _log;

    public string Label => "Check for Updates (Nexus)";
    public string Section => NexusModsPlugin.ActionSection;

    public NexusCheckUpdateAction(NexusInstalled installed, NexusApiService api, IPluginLogger log)
    {
        _installed = installed;
        _api      = api;
        _log      = log;
    }

    public bool IsVisible(IReadOnlyList<IModInfo> mods)
        => mods is [var mod] && _installed.Of(mod) != null;

    public async Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        var mod   = mods[0];
        if (_installed.Of(mod) is not { } entry)
            return $"[Nexus] {mod.Name} did not come from Nexus.";

        _log.Log($"[Nexus] Checking for updates: {mod.Name}…");

        try
        {
            var filesResponse = await _api.GetFilesAsync(entry.Domain, entry.ModId);

            var mainFile = filesResponse.Files
                .Where(f => f.CategoryName.Contains("MAIN", StringComparison.OrdinalIgnoreCase) || f.IsPrimary)
                .OrderByDescending(f => f.UploadedTimestamp)
                .FirstOrDefault()
                ?? filesResponse.Files.OrderByDescending(f => f.UploadedTimestamp).FirstOrDefault();

            if (mainFile == null)
                return $"{mod.Name}: no files found on Nexus.";

            if (mainFile.FileId == entry.FileId)
                return $"{mod.Name} is up to date (v{mainFile.Version}).";

            string nexusUrl = $"https://www.nexusmods.com/{entry.Domain}/mods/{entry.ModId}";
            _log.Log($"[Nexus] Update available for {mod.Name}: v{mod.Version} → v{mainFile.Version}");

            await Dispatcher.UIThread.InvokeAsync(() => ShowUpdateDialogAsync(mod.Name, mod.Version, mainFile.Version, nexusUrl, _log));
            return null;
        }
        catch (Exception ex)
        {
            _log.LogError($"[Nexus] Update check failed for {mod.Name}", ex);
            return $"Update check failed: {ex.Message}";
        }
    }

    private static async Task ShowUpdateDialogAsync(string modName, string currentVersion, string latestVersion, string nexusUrl, IPluginLogger log)
    {
        var mainWindow = CmmWindow.Main;
        if (mainWindow == null) return;

        bool download = await CmmAsk.ConfirmAsync(mainWindow,
            $"Update available for {modName}",
            $"Installed: v{currentVersion}    →    Latest: v{latestVersion}",
            confirmLabel: "Download", cancelLabel: "Close", destructive: false,
            windowTitle: "Update Available");

        if (download) NexusPage.Open(nexusUrl, log);
    }
}
