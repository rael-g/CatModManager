using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>One group the user can tick, and whether it is ticked.</summary>
public partial class GroupChoice : ObservableObject
{
    public GroupChoice(string name, GroupFilterViewModel owner)
    {
        Name   = name;
        _owner = owner;
    }

    private readonly GroupFilterViewModel _owner;

    public string Name { get; }

    [ObservableProperty] private bool _isSelected;

    /// <summary>
    /// Renaming and dissolving reach the mods through the filter's owner. The choice knows a group's
    /// name and nothing about who is in it.
    /// </summary>
    [RelayCommand] private void Rename()   => _owner.Rename?.Invoke(Name);
    [RelayCommand] private void Dissolve() => _owner.Dissolve?.Invoke(Name);

    partial void OnIsSelectedChanged(bool value) => _owner.OnChoiceChanged();
}

/// <summary>
/// Which groups the user has ticked, and whether a mod has to be in all of them or just one.
///
/// Ticking is a view preference: it decides which rows are listed and never what is deployed.
/// </summary>
public partial class GroupFilterViewModel : ObservableObject
{
    /// <summary>Raised when the ticked set or the match rule changes.</summary>
    public event Action? Changed;

    /// <summary>
    /// What a group offers beyond being ticked, wired by whoever owns the mods. Unset, the menu
    /// items do nothing, because the filter has no mods to rewrite.
    /// </summary>
    public Action<string>? Rename   { get; set; }
    public Action<string>? Dissolve { get; set; }

    public ObservableCollection<GroupChoice> Choices { get; } = new();

    /// <summary>
    /// Whether a mod has to be in every ticked group rather than in any of them. A collection is a
    /// group like any other, so "the animation mods in my collection" is this rule and nothing else.
    /// </summary>
    [ObservableProperty] private bool _matchAll;

    /// <summary>Narrows the choices offered, without unticking what is out of sight.</summary>
    [ObservableProperty] private string? _searchText;

    public IEnumerable<GroupChoice> VisibleChoices =>
        string.IsNullOrWhiteSpace(SearchText)
            ? Choices
            : Choices.Where(c => c.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<string> Selected =>
        Choices.Where(c => c.IsSelected).Select(c => c.Name).ToList();

    public bool IsFiltering => Choices.Any(c => c.IsSelected);

    /// <summary>What the filter button says: the tick count, or that nothing is filtered.</summary>
    public string Summary => Selected.Count switch
    {
        0 => "All groups",
        1 => Selected[0],
        var n => $"{n} groups",
    };

    /// <summary>Whether the mod, given the groups it belongs to, survives the filter.</summary>
    public bool Admits(IReadOnlyList<string> modGroups)
    {
        var selected = Selected;
        if (selected.Count == 0) return true;

        return MatchAll
            ? selected.All(g => modGroups.Contains(g, StringComparer.OrdinalIgnoreCase))
            : selected.Any(g => modGroups.Contains(g, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Offers exactly the groups that are in use, keeping what was ticked ticked. A group that fell
    /// out of use goes away, and its tick goes with it — a filter on a group no mod is in lists
    /// nothing, which reads as an empty list rather than as a filter to clear.
    /// </summary>
    public void Sync(IEnumerable<string> groupsInUse)
    {
        var wanted = groupsInUse.Where(g => !string.IsNullOrWhiteSpace(g))
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
                                .ToList();

        if (Choices.Select(c => c.Name).SequenceEqual(wanted, StringComparer.Ordinal)) return;

        var ticked = Selected.ToHashSet(StringComparer.OrdinalIgnoreCase);

        Choices.Clear();
        foreach (var name in wanted)
            Choices.Add(new GroupChoice(name, this) { IsSelected = ticked.Contains(name) });

        OnPropertyChanged(nameof(VisibleChoices));
        OnChoiceChanged();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var choice in Choices) choice.IsSelected = false;
    }

    partial void OnMatchAllChanged(bool value)      => OnChoiceChanged();
    partial void OnSearchTextChanged(string? value) => OnPropertyChanged(nameof(VisibleChoices));

    internal void OnChoiceChanged()
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(IsFiltering));
        OnPropertyChanged(nameof(Summary));
        Changed?.Invoke();
    }
}
