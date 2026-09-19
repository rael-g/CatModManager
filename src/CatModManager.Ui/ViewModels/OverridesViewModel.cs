using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// What this profile kept out of the game folder, away from the mods it was kept from.
///
/// A capture folder deploys like a mod and used to be shown as one, which made a list of things the
/// user installed include a thing he never installed. It belongs to the profile that filled it and
/// goes with it: there is nothing to remove here, only somewhere to open.
/// </summary>
public partial class OverridesViewModel : ObservableObject
{
    private readonly ModListViewModel _mods;
    private readonly Func<string, Task> _openFolder;

    public OverridesViewModel(ModListViewModel mods, Func<string, Task> openFolder)
    {
        _mods       = mods;
        _openFolder = openFolder;

        Folders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    /// The list the mod list keeps, not a copy of it. A copy would be rebuilt when the collection
    /// changes, and what makes a row one of these is a flag written onto a row that is already
    /// there — which the collection never reports.
    /// </summary>
    public ObservableCollection<Mod> Folders => _mods.Overrides;

    public bool IsEmpty => Folders.Count == 0;

    /// <summary>
    /// The folder whose contents the inspector is showing. A capture folder is never in the mod
    /// list, so selecting one here is the only way to read what is in it.
    /// </summary>
    [ObservableProperty] private Mod? _selected;

    /// <summary>Points the inspector at a folder. Wired by the host, which owns the inspector.</summary>
    public Action<Mod?>? Inspect { get; set; }

    partial void OnSelectedChanged(Mod? value)
    {
        if (value != null) Inspect?.Invoke(value);
    }

    [RelayCommand]
    private async Task OpenFolder(Mod? folder)
    {
        if (folder != null) await _openFolder(folder.ModRootPath);
    }
}
