using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CmmPlugin.REEngine.Services;

/// <summary>
/// Gives each deployed pak a numeric prefix, so the loader hands out its patch slots in the order
/// the mod list is in. The loader assigns them by enumeration order, which is alphabetical, and a
/// pak keeps whatever name its author chose.
/// </summary>
public sealed class PakOrderRewriter : IDeployPathRewriter, IVfsLifecycleHook
{
    private const string PakFolder = @"pak_mods\";
    private const int    MinWidth  = 3;

    private int _width = MinWidth;

    /// <summary>
    /// Widens the prefix for a mod list long enough to need it: zero-padding to a width the highest
    /// priority does not fit in would sort 1000 before 999.
    /// </summary>
    public Task OnBeforeMountAsync(MountInfo info)
    {
        int highest = info.ActiveMods.Count == 0 ? 0 : info.ActiveMods.Max(m => m.Priority);
        _width = Math.Max(MinWidth, highest.ToString(CultureInfo.InvariantCulture).Length);
        return Task.CompletedTask;
    }

    public Task OnAfterUnmountAsync(string mountPath) => Task.CompletedTask;

    public string? Rewrite(string destination, IModInfo owner)
    {
        if (!destination.StartsWith(PakFolder, StringComparison.OrdinalIgnoreCase)) return null;
        if (!destination.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))      return null;

        string name = destination[PakFolder.Length..];
        if (name.Length == 0 || name.Contains('\\')) return null;

        return PakFolder + owner.Priority.ToString("D" + _width, CultureInfo.InvariantCulture)
                         + "_" + name;
    }
}
