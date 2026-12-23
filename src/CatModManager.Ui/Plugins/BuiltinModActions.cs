using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

/// <param name="ask">
/// Asks for one of the mount points, given the id in use now. Null means the user declined.
/// </param>
internal sealed class ChangeMountPointAction(
    IModManagerState state, Func<IReadOnlyList<MountPoint>, string?, Task<string?>> ask) : IModAction
{
    public string Label   => "Change Mount Point";
    public string Section => ModActionSection.MountPoint;

    public bool IsEnabled(IReadOnlyList<IModInfo> mods) => mods.Count > 0 && state.MountPoints.Count > 1;

    public async Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        var points = state.MountPoints;
        if (points.Count <= 1) return "This game has a single mount point.";

        var inUse = mods.Select(m => m.MountPointId ?? points[0].Id)
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (await ask(points, inUse is [var only] ? only : null) is not { } chosen) return null;

        state.ChangeTogether(() => { foreach (var mod in mods) mod.MountPointId = chosen; });
        return null;
    }
}

internal sealed class RemoveModsAction(IModManagerState state) : IModAction
{
    public string Label         => "Remove Mod";
    public string Section       => ModActionSection.Remove;
    public bool   IsDestructive => true;

    public async Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        var what = mods is [var one] ? one.Name : $"{mods.Count} mods";
        return await state.RemoveModsAsync(mods) ? $"Removed {what}." : null;
    }
}

internal sealed class RescanModsAction(IModManagerState state) : IModAction
{
    public string Label   => "Rescan Mods Folder";
    public string Section => ModActionSection.List;

    public bool IsVisible(IReadOnlyList<IModInfo> mods) => mods.Count <= 1;
    public bool IsEnabled(IReadOnlyList<IModInfo> mods) => true;

    public async Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
    {
        await state.RescanModsAsync();
        return null;
    }
}
