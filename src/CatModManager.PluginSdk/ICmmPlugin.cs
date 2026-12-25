using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>
/// Minimum contract every CMM plugin must implement. Its id, name, version and author are not asked
/// of it: they come from the metadata of its assembly, whose name is the id.
/// </summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface ICmmPlugin
{
    void Initialize(IPluginContext context);

    /// <summary>Called before the plugin is unloaded. Override to release resources.</summary>
    Task ShutdownAsync() => Task.CompletedTask;
}

