using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.ViewModels;

internal static class MountPointNames
{
    /// <summary>
    /// The name of the mount point the mod is deployed to, the first one when it names none. Its id
    /// when that mount point no longer exists, and null when there is none to name.
    /// </summary>
    public static string? Of(IModInfo mod, IReadOnlyList<MountPoint> points) =>
        string.IsNullOrEmpty(mod.MountPointId)
            ? points.FirstOrDefault()?.Name
            : points.FirstOrDefault(p => string.Equals(p.Id, mod.MountPointId, StringComparison.OrdinalIgnoreCase))?.Name
              ?? mod.MountPointId;
}
