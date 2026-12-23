using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

/// <summary>
/// Mod action: reinstalls the mod from its original downloaded archive.
/// Visible only when a source archive is tracked and still exists on disk.
/// </summary>
internal sealed class NexusReinstallAction : IModAction
{
    private readonly NexusModTrackingService                    _tracking;
    private readonly Action<string, FomodPreset?>               _installCallback;
    private readonly IPluginLogger                              _log;

    public string Label => "Reinstall (Nexus)";
    public string Section => NexusModsPlugin.ActionSection;

    public NexusReinstallAction(
        NexusModTrackingService tracking,
        Action<string, FomodPreset?> installCallback,
        IPluginLogger log)
    {
        _tracking        = tracking;
        _installCallback = installCallback;
        _log             = log;
    }

    public bool IsVisible(IReadOnlyList<IModInfo> mods)
    {
        if (mods is not [var mod]) return false;
        var entry = _tracking.GetEntry(mod.ModRootPath);
        return entry?.SourceArchivePath != null && File.Exists(entry.SourceArchivePath);
    }

    public Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        var mod   = mods[0];
        var entry = _tracking.GetEntry(mod.ModRootPath);
        if (entry?.SourceArchivePath == null || !File.Exists(entry.SourceArchivePath))
            return Task.FromResult<string?>($"[Nexus] Archive not found for {mod.Name}.");

        _log.Log($"[Nexus] Reinstalling {mod.Name} from {Path.GetFileName(entry.SourceArchivePath)}");
        _installCallback(entry.SourceArchivePath, null);
        return Task.FromResult<string?>(null);
    }
}

