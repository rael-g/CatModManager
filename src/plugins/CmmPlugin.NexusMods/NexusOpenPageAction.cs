using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

/// <summary>
/// Mod action: opens the mod's page on Nexus in the browser. Visible only for
/// a mod that came from Nexus, which is what gives the game domain and the mod id the address needs.
/// </summary>
internal sealed class NexusOpenPageAction : IModAction
{
    private readonly NexusInstalled          _installed;
    private readonly IPluginLogger           _log;

    public string Label => "Open on Nexus";
    public string Section => NexusModsPlugin.ActionSection;

    public NexusOpenPageAction(NexusInstalled installed, IPluginLogger log)
    {
        _installed = installed;
        _log       = log;
    }

    public bool IsVisible(IReadOnlyList<IModInfo> mods)
        => mods is [var mod] && _installed.Of(mod) != null;

    public Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        var mod   = mods[0];
        if (_installed.Of(mod) is not { } entry)
            return Task.FromResult<string?>($"[Nexus] {mod.Name} did not come from Nexus.");

        return Task.FromResult(NexusPage.Open(entry.Domain, entry.ModId, _log));
    }
}

/// <summary>Opens a mod's page on Nexus, and says so when the browser cannot be reached.</summary>
internal static class NexusPage
{
    public static string? Open(string gameDomain, int modId, IPluginLogger log)
        => Open($"https://www.nexusmods.com/{gameDomain}/mods/{modId}", log);

    public static string? Open(string url, IPluginLogger log)
    {
        if (DesktopOpen.Try(url) is not { } failure) return null;

        log.LogError($"[Nexus] Could not open {url}: {failure}");
        return $"Could not open the browser: {failure}";
    }
}
