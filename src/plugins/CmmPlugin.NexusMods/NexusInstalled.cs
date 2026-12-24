using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

/// <summary>An installed mod that is a file of a Nexus mod.</summary>
public sealed record NexusInstalledMod(InstalledOrigin Installed, string Domain, int ModId, int FileId);

/// <summary>Which installed mods came from Nexus, as CMM records them.</summary>
public sealed class NexusInstalled(IModOrigins origins)
{
    public IReadOnlyList<NexusInstalledMod> All() =>
        origins.From(NexusDownloadSource.SourceId)
            .Select(o => NexusReference.TryMod(o.Origin.Reference, out var domain, out var modId, out var fileId)
                ? new NexusInstalledMod(o, domain, modId, fileId)
                : null)
            .OfType<NexusInstalledMod>()
            .ToList();

    public NexusInstalledMod? Of(IModInfo mod) =>
        All().FirstOrDefault(m => string.Equals(m.Installed.ModFolder, mod.ModRootPath, StringComparison.OrdinalIgnoreCase));
}
