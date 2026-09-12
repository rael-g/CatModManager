using System;
using System.Diagnostics;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

/// <summary>
/// Right-click context menu action: opens the mod's page on Nexus in the browser. Visible only for
/// a mod that was tracked, which is what holds the game domain and the mod id the address needs.
/// </summary>
internal sealed class NexusOpenPageAction : IModContextAction
{
    private readonly NexusModTrackingService _tracking;
    private readonly IPluginLogger           _log;

    public string Label => "Open on Nexus";

    public NexusOpenPageAction(NexusModTrackingService tracking, IPluginLogger log)
    {
        _tracking = tracking;
        _log      = log;
    }

    public bool IsVisible(IModInfo? mod)
        => mod != null && _tracking.IsTracked(mod.ModRootPath);

    public Task<string?> ExecuteAsync(IModInfo mod)
    {
        var entry = _tracking.GetEntry(mod.ModRootPath);
        if (entry == null)
            return Task.FromResult<string?>($"[Nexus] No tracking entry found for {mod.Name}.");

        return Task.FromResult(NexusPage.Open(entry.GameDomain, entry.ModId, _log));
    }
}

/// <summary>Opens a mod's page on Nexus, and says so when the browser cannot be reached.</summary>
internal static class NexusPage
{
    public static string? Open(string gameDomain, int modId, IPluginLogger log)
        => Open($"https://www.nexusmods.com/{gameDomain}/mods/{modId}", log);

    public static string? Open(string url, IPluginLogger log)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            log.LogError($"[Nexus] Could not open {url}", ex);
            return $"Could not open the browser: {ex.Message}";
        }
    }
}
