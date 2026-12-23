using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>One of the mod's groups, as the editor draws it.</summary>
public class ModGroupChip
{
    public ModGroupChip(string name, bool isMain)
    {
        Name   = name;
        IsMain = isMain;
    }

    public string Name   { get; }

    /// <summary>Whether this is the group the list sections the mod under.</summary>
    public bool   IsMain { get; }
}

/// <summary>
/// The mod's whole group membership, editable: a chip per group, one of them the main one, and a
/// field that offers the groups already in use before it offers to create another.
/// </summary>
public partial class ModGroupsEditorViewModel : ObservableObject
{
    /// <summary>
    /// Every group the installation is using, wired by the host. Unset, nothing is suggested and the
    /// field still creates.
    /// </summary>
    public Func<IEnumerable<string>>? KnownGroups { get; set; }

    public ObservableCollection<ModGroupChip> Chips { get; } = new();

    /// <summary>What the user is typing: the name of a group to join, existing or not.</summary>
    [ObservableProperty] private string? _draft;

    /// <summary>Points the editor at a mod, or at none.</summary>
    public void Show(IModInfo? mod)
    {
        if (_mod != null) _mod.PropertyChanged -= OnModChanged;
        _mod = mod;
        if (_mod != null) _mod.PropertyChanged += OnModChanged;

        Draft = null;
        RebuildChips();
    }

    /// <summary>
    /// The groups in use that the mod is not in yet and that match what is typed. Typing nothing
    /// offers all of them, because picking from a list is the common case and creating is the rare
    /// one.
    /// </summary>
    public IEnumerable<string> Suggestions =>
        (KnownGroups?.Invoke() ?? Enumerable.Empty<string>())
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(g => !IsMember(g))
            .Where(g => string.IsNullOrWhiteSpace(Draft) ||
                        g.Contains(Draft.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(g => g, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether what is typed names a group that does not exist yet.</summary>
    public bool IsNewGroup =>
        !string.IsNullOrWhiteSpace(Draft) &&
        !IsMember(Draft) &&
        !(KnownGroups?.Invoke() ?? Enumerable.Empty<string>())
            .Any(g => string.Equals(g, Draft.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>For when the groups in use changed elsewhere.</summary>
    public void RefreshSuggestions()
    {
        OnPropertyChanged(nameof(Suggestions));
        OnPropertyChanged(nameof(IsNewGroup));
    }

    [RelayCommand(CanExecute = nameof(CanJoinDraft))]
    private void JoinDraft() => Join(Draft!);

    private bool CanJoinDraft() =>
        _mod != null && !string.IsNullOrWhiteSpace(Draft) && !IsMember(Draft);

    /// <summary>Puts the mod in a group. Its first group is also its main one.</summary>
    [RelayCommand]
    public void Join(string group)
    {
        if (_mod == null || string.IsNullOrWhiteSpace(group)) return;

        _mod.JoinGroup(group);
        Draft = null;
    }

    [RelayCommand]
    private void Leave(ModGroupChip chip) => _mod?.LeaveGroup(chip.Name);

    /// <summary>Promotes a group the mod is already in to the one the list sections it under.</summary>
    [RelayCommand]
    private void MakeMain(ModGroupChip chip)
    {
        if (_mod != null) _mod.Group = chip.Name;
    }

    private IModInfo? _mod;

    private bool IsMember(string? group) =>
        _mod != null && !string.IsNullOrWhiteSpace(group) &&
        _mod.Groups.Contains(group.Trim(), StringComparer.OrdinalIgnoreCase);

    private void OnModChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IModInfo.Group) or nameof(IModInfo.Groups)) RebuildChips();
    }

    partial void OnDraftChanged(string? value)
    {
        JoinDraftCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(Suggestions));
        OnPropertyChanged(nameof(IsNewGroup));
    }

    private void RebuildChips()
    {
        Chips.Clear();

        if (_mod != null)
            foreach (var group in _mod.Groups.OrderByDescending(g => g == _mod.Group)
                                             .ThenBy(g => g, StringComparer.OrdinalIgnoreCase))
                Chips.Add(new ModGroupChip(group, group == _mod.Group));

        JoinDraftCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(Suggestions));
        OnPropertyChanged(nameof(IsNewGroup));
    }
}
