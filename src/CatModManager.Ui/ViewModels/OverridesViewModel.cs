using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// What this profile kept out of the game folder, away from the mods it was kept from.
///
/// A capture folder deploys like a mod and used to be shown as one, which made a list of things the
/// user installed include a thing he never installed — and one he must not delete by reflex, because
/// the files in it exist nowhere else.
/// </summary>
public partial class OverridesViewModel : ObservableObject
{
    private readonly ModListViewModel _mods;
    private readonly Func<string, Task> _openFolder;
    private readonly Func<Mod, Task>    _remove;

    public OverridesViewModel(ModListViewModel mods, Func<string, Task> openFolder,
                              Func<Mod, Task> remove)
    {
        _mods       = mods;
        _openFolder = openFolder;
        _remove     = remove;

        Folders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    /// The list the mod list keeps, not a copy of it. A copy would be rebuilt when the collection
    /// changes, and what makes a row one of these is a flag written onto a row that is already
    /// there — which the collection never reports.
    /// </summary>
    public ObservableCollection<Mod> Folders => _mods.Overrides;

    public bool IsEmpty => Folders.Count == 0;

    [RelayCommand]
    private async Task OpenFolder(Mod? folder)
    {
        if (folder != null) await _openFolder(folder.ModRootPath);
    }

    /// <summary>
    /// Removes the folder, the same way removing a mod does: off the list, off the disk, out of the
    /// game's inventory. What is in it exists nowhere else, and that is what makes it a removal and
    /// not a hiding.
    /// </summary>
    [RelayCommand]
    private async Task Remove(Mod? folder)
    {
        if (folder != null) await _remove(folder);
    }
}
