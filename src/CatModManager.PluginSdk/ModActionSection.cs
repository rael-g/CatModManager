namespace CatModManager.PluginSdk;

/// <summary>The sections CMM's own <see cref="IModActionEntry"/>s are shown in.</summary>
public static class ModActionSection
{
    /// <summary>Going somewhere to look at the mod.</summary>
    public const string Open = "open";

    /// <summary>Which groups the mods are in.</summary>
    public const string Groups = "groups";

    /// <summary>Turning mods on and off.</summary>
    public const string State = "state";

    /// <summary>Where the mods are deployed.</summary>
    public const string MountPoint = "mount-point";

    /// <summary>Taking mods away.</summary>
    public const string Remove = "remove";

    /// <summary>The list itself, whatever is selected.</summary>
    public const string List = "list";
}
