using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CatModManager.Ui.ViewModels;

/// <summary>The INFO tab: the inspected mod, and what can be done to it from there.</summary>
public partial class InfoTabViewModel : ObservableObject
{
    private readonly IModManagerState _state;
    private readonly IModAction       _openFolder;
    private readonly IModAction       _changeMountPoint;
    private readonly IModAction       _remove;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCapture), nameof(MountPointName), nameof(IsPinned))]
    private IModInfo? _mod;

    public InfoTabViewModel(
        IModManagerState state, IModAction openFolder, IModAction changeMountPoint, IModAction remove)
    {
        _state            = state;
        _openFolder       = openFolder;
        _changeMountPoint = changeMountPoint;
        _remove           = remove;

        Groups = new ModGroupsEditorViewModel { KnownGroups = () => state.AllMods.SelectMany(m => m.Groups) };

        state.InspectedModChanged += () => Mod = state.InspectedMod;
        state.ModsChanged         += () =>
        {
            Groups.RefreshSuggestions();
            OnPropertyChanged(nameof(MountPointName));
        };
        Mod = state.InspectedMod;
    }

    /// <summary>The groups the shown mod is in, and the way to change them.</summary>
    public ModGroupsEditorViewModel Groups { get; }

    public bool IsCapture => Mod?.IsOverwrite ?? false;

    public string? MountPointName => Mod is { } mod ? ModMountPoint.NameOf(mod, _state.MountPoints) : null;

    /// <summary>Whether the mod is held in the high-priority band.</summary>
    public bool IsPinned
    {
        get => Mod?.IsPinned ?? false;
        set
        {
            if (Mod is not { } mod || mod.IsPinned == value) return;
            _state.SetPinned(mod, value);
            OnPropertyChanged();
        }
    }

    public Task OpenFolderAsync()       => RunAsync(_openFolder);
    public Task ChangeMountPointAsync() => RunAsync(_changeMountPoint);
    public Task RemoveAsync()           => RunAsync(_remove);

    private async Task RunAsync(IModAction action)
    {
        if (Mod is not { } mod) return;

        IReadOnlyList<IModInfo> mods = [mod];
        if (!action.IsVisible(mods)) return;

        try
        {
            Task<string?>? running = null;
            _state.ChangeTogether(() => running = action.ExecuteAsync(mods));

            if (running != null && await running is { Length: > 0 } message) _state.ShowStatus(message);
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"ERROR: {ex.Message}");
            throw;
        }
    }

    partial void OnModChanged(IModInfo? oldValue, IModInfo? newValue)
    {
        if (oldValue != null) oldValue.PropertyChanged -= OnShownModChanged;
        if (newValue != null) newValue.PropertyChanged += OnShownModChanged;

        Groups.Show(newValue);
    }

    private void OnShownModChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IModInfo.IsPinned)) OnPropertyChanged(nameof(IsPinned));

        if (e.PropertyName == nameof(IModInfo.MountPointId))
            OnPropertyChanged(nameof(MountPointName));
    }
}
