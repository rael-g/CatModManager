using System.IO;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>
/// Hands out one <see cref="IPluginSettings"/> per owner — CMM itself or a plugin — each kept in
/// <c>settings/&lt;owner&gt;.json</c> under the app data folder.
/// </summary>
public sealed class SettingsStores
{
    /// <summary>The owner id CMM keeps its own preferences under.</summary>
    public const string Cmm = "cmm";

    private readonly string        _root;
    private readonly IPluginLogger _log;

    public SettingsStores(ICatPathService paths, IPluginLogger log)
    {
        _root = Path.Combine(paths.BaseDataPath, "settings");
        _log  = log;
    }

    public IPluginSettings For(string ownerId)
        => new PluginSettingsFile(Path.Combine(_root, ownerId + ".json"), new PhysicalFileService(), _log);
}
