using System.IO;

namespace CatModManager.Core.Plugins;

/// <summary>Where the files of the plugins are under the data folder.</summary>
internal sealed record PluginPaths(string DataRoot)
{
    public string Installed => Path.Combine(DataRoot, "installed-plugins");

    public string Staging => Path.Combine(Installed, ".staging");

    public string Folder(string id) => Path.Combine(Installed, id);

    public string Folder(string id, string version) => Path.Combine(Installed, id, version);

    public string Data(string id) => Path.Combine(DataRoot, "plugins", id);

    public string Settings(string id) => Path.Combine(DataRoot, "settings", id + ".json");

    public string Copies => Path.Combine(DataRoot, "plugin-copies");

    public string Copy(string id) => Path.Combine(Copies, id);
}
