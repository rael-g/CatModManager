using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

/// <summary>
/// Mod action: reinstalls the mod from the package it was installed from. Visible only for a mod that
/// came from Nexus while that package is on disk.
/// </summary>
internal sealed class NexusReinstallAction : IModAction
{
    private readonly NexusInstalled   _installed;
    private readonly IDownloads       _downloads;
    private readonly IModManagerState _state;
    private readonly IPluginLogger    _log;

    public string Label => "Reinstall (Nexus)";
    public string Section => NexusModsPlugin.ActionSection;

    public NexusReinstallAction(NexusInstalled installed, IDownloads downloads, IModManagerState state,
        IPluginLogger log)
    {
        _installed = installed;
        _downloads = downloads;
        _state     = state;
        _log       = log;
    }

    public bool IsVisible(IReadOnlyList<IModInfo> mods) =>
        mods is [var mod] && _installed.Of(mod) is { } entry && Package(entry).Path != null;

    public Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        var mod = mods[0];
        if (_installed.Of(mod) is not { } entry || Package(entry) is not { Path: { } package } found)
            return Task.FromResult<string?>($"[Nexus] Archive not found for {mod.Name}.");

        _log.Log($"[Nexus] Reinstalling {mod.Name} from {Path.GetFileName(package)}");

        _state.RequestInstallMod(new InstallRequest(package)
        {
            FolderToUpdate = mod.ModRootPath,
            Origin = entry.Installed.Origin,
            Name = found.Listed?.Name,
            Version = found.Listed?.Version,
            Group = found.Listed?.Group
        });
        return Task.FromResult<string?>(null);
    }

    /// <summary>The file in the download list, else the one of that name in the downloads folder.</summary>
    private (string? Path, DownloadItem? Listed) Package(NexusInstalledMod entry)
    {
        var listed = _downloads.Items.FirstOrDefault(i =>
            i.GameId == entry.Installed.GameId && i.Source == entry.Installed.Origin.Source &&
            i.Reference == entry.Installed.Origin.Reference && File.Exists(i.FilePath));
        if (listed != null) return (listed.FilePath, listed);

        if (_state.DownloadsFolderPath is not { Length: > 0 } folder ||
            entry.Installed.PackageName is not { } name) return (null, null);

        var path = System.IO.Path.Combine(folder, name);
        return (File.Exists(path) ? path : null, null);
    }
}
