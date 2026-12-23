using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>Read/write view of a mod exposed to plugins — no dependency on CatModManager.Core.</summary>
public interface IModInfo
{
    string Name     { get; set; }
    string Version  { get; set; }

    /// <summary>
    /// The mod's main group, the one the list sections by. Setting it also joins the group, and
    /// leaves the mod in every group it was already in.
    /// </summary>
    string Group    { get; set; }

    /// <summary>Every group the mod is in, the main one included.</summary>
    IReadOnlyList<string> Groups { get; }

    /// <summary>
    /// Joins a group, creating it if nothing is in it yet. A mod that was in no group gets it as
    /// its main one.
    /// </summary>
    void JoinGroup(string group);

    /// <summary>Leaves a group. Leaving the main one promotes another the mod is in.</summary>
    void LeaveGroup(string group);

    string ModRootPath { get; }

    /// <summary>
    /// Whether this is a capture folder: files a profile kept out of the game folder, rather than
    /// something the user installed. It deploys like a mod, and its files exist nowhere else.
    /// </summary>
    bool   IsOverwrite { get; }

    bool   IsEnabled { get; set; }

    /// <summary>
    /// Which of <see cref="IModManagerState.MountPoints"/> this mod is deployed to, or null for the
    /// first one. An id that is not among them deploys the mod nowhere.
    /// </summary>
    string? MountPointId { get; set; }

    /// <summary>
    /// Where this mod sits in the load order, highest first. Read-only because it is derived from
    /// the list's order rather than stored: writing it would be overwritten by the next reorder.
    /// To change it, hand <see cref="IModManagerState.SetLoadOrder"/> the order you want.
    /// </summary>
    int    Priority  { get; }
}

