using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Models;
using CmmPlugin.BethesdaTools.Services;

namespace CmmPlugin.BethesdaTools.Tabs;

/// <summary>The plugin order of the open profile. Every change is saved as it is made.</summary>
public partial class PluginsTabViewModel : ObservableObject
{
    private readonly PluginOrders     _orders;
    private readonly IModManagerState _state;

    private long _profileId;
    private bool _showing;
    private bool _moved;

    public ObservableCollection<EspEntry> Entries { get; } = new();

    [ObservableProperty]
    private string _status = "Select a Bethesda game to manage load order.";

    /// <summary>True when a supported Bethesda game is active and its plugins.txt was located.</summary>
    [ObservableProperty]
    private bool _canEdit;

    public PluginsTabViewModel(PluginOrders orders, IModManagerState state)
    {
        _orders = orders;
        _state  = state;
        Refresh();
    }

    [RelayCommand]
    public void Refresh()
    {
        var (game, file) = Find();
        if (game == null)
        {
            Nothing(string.IsNullOrEmpty(_state.GameExecutablePath)
                ? "No game executable configured."
                : $"Not recognized as a supported Bethesda game (executable '{_state.GameExecutablePath}', folder '{_state.DataFolderPath}').");
            return;
        }

        if (file == null)
        {
            Nothing($"{game.GameFolder}: could not locate the game's Wine/Proton prefix. " +
                    "Launch the game once through Steam, then refresh.");
            return;
        }

        _profileId = _state.Profiles.FirstOrDefault(p => p.IsOpen)?.Id ?? 0;
        if (_profileId == 0)
        {
            Nothing($"{game.GameFolder}: no profile is open.");
            return;
        }

        Show(_orders.Show(file, _profileId));
        CanEdit = true;
        Status = $"{game.GameFolder}: {Entries.Count} plugins ({Entries.Count(e => e.IsEnabled)} enabled).";
    }

    /// <summary>
    /// Moves <paramref name="held"/> into the place <paramref name="displaced"/> occupies, and
    /// renumbers the load order to match. <see cref="SaveMoves"/> saves it.
    /// </summary>
    public void MovePast(EspEntry held, EspEntry displaced)
    {
        int from = Entries.IndexOf(held);
        int to   = Entries.IndexOf(displaced);
        if (from < 0 || to < 0 || from == to) return;

        Entries.Move(from, to);
        Renumber();
        _moved = true;
    }

    public void SaveMoves()
    {
        if (!_moved) return;
        _moved = false;

        var arranged = Entries.Select(e => e.FileName).ToList();
        Change(plugins => PluginOrder.Arrange(plugins, arranged
            .Select(name => plugins.FirstOrDefault(p => Same(p.Name, name)))
            .OfType<PluginState>()
            .ToList()));
    }

    /// <summary>
    /// Turns every listed plugin on or off. The list has no filter, so "all" is the load order in
    /// full, including the masters, which the game will not start without.
    /// </summary>
    [RelayCommand] public void EnableAll()  => SetAllEnabled(true);
    [RelayCommand] public void DisableAll() => SetAllEnabled(false);

    private void SetAllEnabled(bool enabled)
    {
        if (Change(plugins => plugins.Select(p => p with { Enabled = enabled }).ToList()))
            Status = $"{Entries.Count(e => e.IsEnabled)} of {Entries.Count} plugins enabled.";
    }

    [RelayCommand]
    public void SortMastersFirst()
    {
        if (Change(plugins => plugins.OrderByDescending(p => PluginOrder.IsMaster(p.Name)).ToList()))
            Status = "Masters moved to the top.";
    }

    private (BethesdaGame? Game, PluginsFile? File) Find() =>
        _orders.Find(_state.GameExecutablePath, _state.DataFolderPath, _state.ActiveMods);

    private bool Change(Func<List<PluginState>, List<PluginState>> change)
    {
        if (!CanEdit || Find().File is not { } file) return false;

        bool saved = _orders.Change(file, _profileId, change);
        Show(_orders.Show(file, _profileId));
        if (!saved) Status = "plugins.txt could not be written: nothing was changed.";
        return saved;
    }

    private void Nothing(string why)
    {
        CanEdit = false;
        Show([]);
        Status = why;
    }

    private void Show(List<PluginState> plugins)
    {
        _showing = true;
        try
        {
            if (!plugins.Select(p => p.Name).SequenceEqual(Entries.Select(e => e.FileName)))
            {
                Entries.Clear();
                foreach (var plugin in plugins)
                {
                    var entry = new EspEntry(plugin.Name, plugin.Enabled, Entries.Count);
                    entry.PropertyChanged += OnEntryChanged;
                    Entries.Add(entry);
                }
            }

            for (int i = 0; i < plugins.Count; i++) Entries[i].IsEnabled = plugins[i].Enabled;
            Renumber();
        }
        finally { _showing = false; }
    }

    private void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_showing || e.PropertyName != nameof(EspEntry.IsEnabled) || sender is not EspEntry entry) return;

        Change(plugins => plugins
            .Select(p => Same(p.Name, entry.FileName) ? p with { Enabled = entry.IsEnabled } : p)
            .ToList());
    }

    private void Renumber()
    {
        for (int i = 0; i < Entries.Count; i++) Entries[i].LoadOrder = i;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
