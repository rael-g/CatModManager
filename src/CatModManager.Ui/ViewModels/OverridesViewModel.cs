using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// The capture folders of the open profile, apart from the mods the user installed. There is
/// nothing to remove here, only somewhere to open: a folder goes with its profile.
/// </summary>
public sealed partial class OverridesViewModel : ObservableObject
{
    private readonly IModManagerState _state;

    public OverridesViewModel(IModManagerState state)
    {
        _state = state;
        _state.ModsChanged         += Refresh;
        _state.InspectedModChanged += () => OnPropertyChanged(nameof(Selected));
        Refresh();
    }

    public IReadOnlyList<OverrideFolder> Folders { get; private set; } = [];

    public bool IsEmpty => Folders.Count == 0;

    /// <summary>
    /// The folder the inspector is showing, or null when it is showing something else. Setting null
    /// asks for nothing: it is what the list does by itself when another screen takes over.
    /// </summary>
    public OverrideFolder? Selected
    {
        get => Folders.FirstOrDefault(f => ReferenceEquals(f.Mod, _state.InspectedMod));
        set { if (value != null && value != Selected) _state.InspectedMod = value.Mod; }
    }

    /// <summary>Why the last folder asked for did not open, or null when it did.</summary>
    [ObservableProperty] private string? _problem;

    [RelayCommand]
    private void OpenFolder(IModInfo? folder)
    {
        if (folder != null)
            Problem = DesktopOpen.Try(folder.ModRootPath) is { } failure
                ? $"Could not open {folder.ModRootPath}: {failure}" : null;
    }

    private void Refresh()
    {
        var folders = _state.AllMods.Where(m => m.IsOverwrite)
            .Select(m => new OverrideFolder(m, ModMountPoint.NameOf(m, _state.MountPoints)))
            .ToList();
        if (folders.SequenceEqual(Folders)) return;

        Folders = folders;
        OnPropertyChanged(nameof(Folders));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Selected));
    }
}
