using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

internal sealed class OpenModFolderAction : IModAction
{
    public string Label   => "Open Folder";
    public string Section => ModActionSection.Open;

    public bool IsEnabled(IReadOnlyList<IModInfo> mods) => mods.Count == 1;

    public Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        var path   = mods[0].ModRootPath;
        var folder = File.Exists(path) ? Path.GetDirectoryName(path)! : path;

        return Task.FromResult(!Directory.Exists(folder)
            ? $"Folder not found: {folder}"
            : DesktopOpen.Try(folder) is { } failure ? $"Could not open {folder}: {failure}" : null);
    }
}

internal sealed class SetModsEnabledAction(string label, bool enabled) : IModAction
{
    public string Label   => label;
    public string Section => ModActionSection.State;

    public Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        foreach (var mod in mods) mod.IsEnabled = enabled;
        return Task.FromResult<string?>(null);
    }
}
