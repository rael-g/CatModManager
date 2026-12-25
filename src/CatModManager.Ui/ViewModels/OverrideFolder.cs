using CatModManager.PluginSdk;

namespace CatModManager.Ui.ViewModels;

/// <param name="MountPoint">The name of the mount point the folder captured from.</param>
public sealed record OverrideFolder(IModInfo Mod, string? MountPoint);
