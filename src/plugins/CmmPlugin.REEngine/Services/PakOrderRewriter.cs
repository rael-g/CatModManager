using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CmmPlugin.REEngine.Services;

/// <summary>
/// Deploys every pak a mod ships into the folder the loader reads, under a numeric prefix, so the
/// patch slots it hands out follow the mod list. It assigns them by enumeration order, which is
/// alphabetical, and a pak keeps whatever name its author chose.
///
/// A pak sitting at the game root is read by nobody, so moving it loses nothing.
///
/// Other engines also ship .pak, and for them this folder means nothing — so nothing is rewritten
/// until the mount is known to be an RE Engine game.
/// </summary>
public sealed class PakOrderRewriter(IPluginLogger log) : IDeployPathRewriter, IVfsLifecycleHook
{
    private const string PakFolder = @"pak_mods\";
    private const int    MinWidth  = 3;

    private bool _isReEngine;
    private int  _width = MinWidth;

    /// <summary>
    /// Settles what the rewrite needs and the destination path cannot say: whose engine this is, and
    /// how wide the prefix has to be. Zero-padding to a width the highest priority does not fit in
    /// would sort 1000 before 999.
    /// </summary>
    public Task OnBeforeMountAsync(MountInfo info)
    {
        _isReEngine = ReEngineDetector.Detect(info.GameExecutablePath, info.GameFolderPath) != null;

        int highest = info.ActiveMods.Count == 0 ? 0 : info.ActiveMods.Max(m => m.Priority);
        _width = Math.Max(MinWidth, highest.ToString(CultureInfo.InvariantCulture).Length);
        return Task.CompletedTask;
    }

    public Task OnAfterUnmountAsync(string mountPath) => Task.CompletedTask;

    public string? Rewrite(string destination, IModInfo owner)
    {
        if (!_isReEngine) return null;
        if (!destination.EndsWith(".pak", StringComparison.OrdinalIgnoreCase)) return null;

        string name = destination.StartsWith(PakFolder, StringComparison.OrdinalIgnoreCase)
            ? destination[PakFolder.Length..]
            : destination;

        if (name.Length == 0 || name.Contains('\\'))
        {
            log.Log($"[REEngine] Could not order pak '{destination}'.");
            return null;
        }

        return PakFolder + owner.Priority.ToString("D" + _width, CultureInfo.InvariantCulture)
                         + "_" + name;
    }
}
