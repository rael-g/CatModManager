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

    public OverridesViewModel(ModListViewModel mods, Func<string, Task> openFolder)
    {
        _mods       = mods;
        _openFolder = openFolder;

        _mods.AllMods.CollectionChanged += (_, _) => Rebuild();
        Rebuild();
    }

    public ObservableCollection<Mod> Folders { get; } = new();

    public bool IsEmpty => Folders.Count == 0;

    private void Rebuild()
    {
        Folders.Clear();
        foreach (var mod in _mods.AllMods.Where(m => m.IsOverwrite)) Folders.Add(mod);

        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private async Task OpenFolder(Mod? folder)
    {
        if (folder != null) await _openFolder(folder.ModRootPath);
    }

    /// <summary>
    /// Takes the folder out of this profile without touching what is in it. For one that belongs to
    /// a profile the user no longer has, or never did: the files stay on disk, where he can look at
    /// them, and the folder comes back the next time a capture lands in it.
    /// </summary>
    [RelayCommand]
    private void Forget(Mod? folder)
    {
        if (folder != null) _mods.AllMods.Remove(folder);
    }
}
