using System.Collections.Generic;
using System.ComponentModel;

namespace CatModManager.PluginSdk;

/// <summary>
/// A mod in the list. It announces its own changes, on whichever thread made them.
/// </summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IModInfo : INotifyPropertyChanged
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

    /// <summary>
    /// Swaps one group for another, the main one staying the main one. Onto a group the mod is
    /// already in, the two merge. Does nothing when the mod is not in <paramref name="from"/>.
    /// </summary>
    void RenameGroup(string from, string to);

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

    /// <summary>Whether it is held above every mod that is not, whatever order is asked for.</summary>
    bool   IsPinned  { get; }

    /// <summary>The mount point as the user reads it, or null when the mod follows the first one.</summary>
    string? MountPointDisplayName { get; }

    /// <summary>Whether its files are still being installed.</summary>
    bool   IsInstalling    { get; }

    /// <summary>How far the install has got, from 0 to 100.</summary>
    double InstallProgress { get; }

    /// <summary>Stops the install under way, if there is one.</summary>
    void   CancelInstall();

    /// <summary>
    /// Why the last install failed, or null when it did not. A mod carrying one is not deployed.
    /// </summary>
    string? InstallError   { get; }
}

