using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CatModManager.Core.Models;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// One folder the user pointed at, while the install dialog is still open: what it will be called,
/// where it mounts, and where it sits in the order they picked.
/// </summary>
public partial class InstallRootRow : ObservableObject
{
    /// <summary>Archive-relative path of the folder. Empty is the archive itself.</summary>
    public string Path { get; }

    public IReadOnlyList<MountPointDef> MountPoints { get; }

    [ObservableProperty] private string _name;
    [ObservableProperty] private MountPointDef? _mountPoint;

    /// <summary>Its place in the order the user picked, counting from one.</summary>
    [ObservableProperty] private int _position;

    /// <summary>
    /// False while this folder is being merged into an earlier one, which is when its own name and
    /// mount point stop meaning anything.
    /// </summary>
    [ObservableProperty] private bool _isOwnMod = true;

    private string _proposedName;

    public InstallRootRow(string path, string name, IReadOnlyList<MountPointDef> mountPoints, MountPointDef? mountPoint)
    {
        Path          = path;
        _name         = name;
        _proposedName = name;
        MountPoints   = mountPoints;
        _mountPoint   = mountPoint;
    }

    /// <summary>
    /// Offers a name, and takes it only while the user has not typed one of their own — a name they
    /// chose is not something a later click gets to overwrite.
    /// </summary>
    public void Propose(string name)
    {
        if (Name == _proposedName) Name = name;
        _proposedName = name;
    }

    public InstallRoot ToRoot() => new(Path, Name, MountPoint?.Id);
}
