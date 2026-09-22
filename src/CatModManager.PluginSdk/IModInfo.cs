namespace CatModManager.PluginSdk;

/// <summary>Read/write view of a mod exposed to plugins — no dependency on CatModManager.Core.</summary>
public interface IModInfo
{
    string Name     { get; set; }
    string Version  { get; set; }
    string Group    { get; set; }
    string ModRootPath { get; }
    bool   IsEnabled { get; set; }

    /// <summary>
    /// Where this mod sits in the load order, highest first. Read-only because it is derived from
    /// the list's order rather than stored: writing it would be overwritten by the next reorder.
    /// To change it, hand <see cref="IModManagerState.SetLoadOrder"/> the order you want.
    /// </summary>
    int    Priority  { get; }
}

