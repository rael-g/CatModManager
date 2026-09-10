using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CatModManager.Core.Models;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// One mod the user carved out of an archive, while the install dialog is still open: the folder
/// they pointed at, what it will be called, and where it mounts.
/// </summary>
public partial class InstallRootRow : ObservableObject
{
    /// <summary>Archive-relative path of the folder. Empty is the archive itself.</summary>
    public string Path { get; }

    public IReadOnlyList<MountPointDef> MountPoints { get; }

    [ObservableProperty] private string _name;
    [ObservableProperty] private MountPointDef? _mountPoint;

    public InstallRootRow(string path, string name, IReadOnlyList<MountPointDef> mountPoints, MountPointDef? mountPoint)
    {
        Path        = path;
        _name       = name;
        MountPoints = mountPoints;
        _mountPoint = mountPoint;
    }

    public InstallRoot ToRoot() => new(Path, Name, MountPoint?.Id);
}
