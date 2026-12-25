using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.ViewModels;

internal static class ModMountPoint
{
    /// <summary>The mount point of that id, the first one for no id, or null when there is none such.</summary>
    public static T? Find<T>(string? id, IReadOnlyList<T> points, Func<T, string> idOf) where T : class =>
        string.IsNullOrEmpty(id)
            ? points.FirstOrDefault()
            : points.FirstOrDefault(p => string.Equals(idOf(p), id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The name of the mount point the mod is deployed to. Its id when that mount point no longer
    /// exists, and null when there is none to name.
    /// </summary>
    public static string? NameOf(IModInfo mod, IReadOnlyList<MountPoint> points) =>
        Find(mod.MountPointId, points, p => p.Id)?.Name ?? mod.MountPointId;
}
