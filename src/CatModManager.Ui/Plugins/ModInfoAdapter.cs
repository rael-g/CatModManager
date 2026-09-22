using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>Wraps Core's Mod as IModInfo so plugins have no Core dependency.</summary>
internal sealed class ModInfoAdapter : IModInfo
{
    private readonly Mod _mod;
    public ModInfoAdapter(Mod mod) => _mod = mod;

    public string Name     { get => _mod.Name;     set => _mod.Name     = value; }
    public string Version  { get => _mod.Version  ?? ""; set => _mod.Version  = value; }
    public string Group { get => _mod.Group ?? ""; set => _mod.Group = value; }
    public string ModRootPath => _mod.ModRootPath;
    public bool   IsEnabled { get => _mod.IsEnabled; set => _mod.IsEnabled = value; }
    public int    Priority  => _mod.Priority;
}
