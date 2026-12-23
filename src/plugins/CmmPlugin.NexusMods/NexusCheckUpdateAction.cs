using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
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
    private readonly NexusModTrackingService _tracking;
    private readonly NexusApiService         _api;
    private readonly IPluginLogger           _log;

    public string Label => "Check for Updates (Nexus)";
    public string Section => NexusModsPlugin.ActionSection;

    public NexusCheckUpdateAction(NexusModTrackingService tracking, NexusApiService api, IPluginLogger log)
    {
        _tracking = tracking;
        _api      = api;
        _log      = log;
    }

    public bool IsVisible(IReadOnlyList<IModInfo> mods)
        => mods is [var mod] && _tracking.IsTracked(mod.ModRootPath);

    public async Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        var mod   = mods[0];
        var entry = _tracking.GetEntry(mod.ModRootPath);
        if (entry == null)
            return $"[Nexus] No tracking entry found for {mod.Name}.";

        _log.Log($"[Nexus] Checking for updates: {mod.Name}…");

        try
        {
            var filesResponse = await _api.GetFilesAsync(entry.GameDomain, entry.ModId);

            var mainFile = filesResponse.Files
                .Where(f => f.CategoryName.Contains("MAIN", StringComparison.OrdinalIgnoreCase) || f.IsPrimary)
                .OrderByDescending(f => f.UploadedTimestamp)
                .FirstOrDefault()
                ?? filesResponse.Files.OrderByDescending(f => f.UploadedTimestamp).FirstOrDefault();

            if (mainFile == null)
                return $"{mod.Name}: no files found on Nexus.";

            if (mainFile.FileId == entry.FileId)
                return $"{mod.Name} is up to date (v{mainFile.Version}).";

            string nexusUrl = $"https://www.nexusmods.com/{entry.GameDomain}/mods/{entry.ModId}";
            _log.Log($"[Nexus] Update available for {mod.Name}: v{entry.Version} → v{mainFile.Version}");

            await Dispatcher.UIThread.InvokeAsync(() => ShowUpdateDialogAsync(mod.Name, entry.Version, mainFile.Version, nexusUrl, _log));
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
        var mainWindow = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (mainWindow == null) return;

        bool download = await CmmAsk.ConfirmAsync(mainWindow,
            $"Update available for {modName}",
            $"Installed: v{currentVersion}    →    Latest: v{latestVersion}",
            confirmLabel: "Download", cancelLabel: "Close", destructive: false,
            windowTitle: "Update Available");

        if (download) NexusPage.Open(nexusUrl, log);
    }
}
