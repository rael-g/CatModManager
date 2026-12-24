using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

/// <summary>
/// Mod action: reinstalls the mod from its original downloaded archive.
/// Visible only when a source archive is tracked and still exists on disk.
/// </summary>
internal sealed class NexusReinstallAction : IModAction
{
    private readonly NexusModTrackingService _tracking;
    private readonly IDownloadSource         _source;
    private readonly IDownloads              _downloads;
    private readonly IModManagerState        _state;
    private readonly IPluginLogger           _log;

    public string Label => "Reinstall (Nexus)";
    public string Section => NexusModsPlugin.ActionSection;

    public NexusReinstallAction(NexusModTrackingService tracking, IDownloadSource source,
        IDownloads downloads, IModManagerState state, IPluginLogger log)
    {
        _tracking  = tracking;
        _source    = source;
        _downloads = downloads;
        _state     = state;
        _log       = log;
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
        if (entry?.SourceArchivePath is not { } archive || !File.Exists(archive))
            return Task.FromResult<string?>($"[Nexus] Archive not found for {mod.Name}.");

        _log.Log($"[Nexus] Reinstalling {mod.Name} from {Path.GetFileName(archive)}");

        var listed = _downloads.Items.FirstOrDefault(i =>
            string.Equals(i.FilePath, archive, StringComparison.OrdinalIgnoreCase));
        _state.RequestInstallMod(new InstallRequest(archive)
        {
            FolderToUpdate = _source.InstalledFolder(
                NexusReference.Mod(entry.GameDomain, entry.ModId, entry.FileId)),
            Name = listed?.Name,
            Version = listed?.Version,
            Group = listed?.Group
        });
        return Task.FromResult<string?>(null);
    }
}
