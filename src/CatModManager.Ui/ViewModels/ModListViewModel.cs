using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// The mod list as a screen: what is shown, in which order, what is selected and what a drag does.
/// It knows only what a plugin could: the mods and everything done to them go through
/// <see cref="IModManagerState"/>.
/// </summary>
public partial class ModListViewModel : ObservableObject
{
    private readonly IModManagerState _state;

    public ModListViewModel(IModManagerState state)
    {
        _state = state;
        _state.ModsChanged         += Refresh;
        _state.InspectedModChanged += FollowTheInspector;
        GroupFilter.Changed  += RebuildDisplayedMods;
        GroupFilter.Rename    = group => RenameGroupCommand.Execute(group);
        GroupFilter.Dissolve  = group => DissolveGroupCommand.Execute(group);
    }

    private IReadOnlyList<IModInfo> AllMods => _state.AllMods;

    /// <summary>The groups a bulk action can name, which are the ones some mod is already in.</summary>
    public IEnumerable<string> GroupsInUse => GroupFilter.Choices.Select(c => c.Name);

    private void Refresh()
    {
        // A drag moves its own row. Rebuilding underneath it would recreate the row containers
        // mid-gesture, and the next hit-test would read a stale one.
        if (_isDragging) return;

        var before = GroupsInUse.ToList();
        GroupFilter.Sync(AllMods.SelectMany(m => m.Groups));
        if (!before.SequenceEqual(GroupsInUse)) OnPropertyChanged(nameof(GroupsInUse));

        OnPropertyChanged(nameof(SelectionEnabledSummary));
        RebuildDisplayedMods();
    }

    private bool _isFollowing;

    /// <summary>Selects what the inspector shows when it is listed here, and lets go otherwise.</summary>
    private void FollowTheInspector()
    {
        var shown = _state.InspectedMod;
        if (ReferenceEquals(shown, SelectedMod)) return;

        _isFollowing = true;
        try { SelectedMod = shown != null && DisplayedMods.Contains(shown) ? shown : null; }
        finally { _isFollowing = false; }
    }

    partial void OnSelectedModChanged(IModInfo? value)
    {
        SelectedRow = value;

        if (!_isRebuilding && !_isFollowing) _state.InspectedMod = value;
    }

    [ObservableProperty] private string? _searchText;
    [ObservableProperty] private IModInfo? _selectedMod;

    /// <summary>Which groups the list is narrowed to. Ticking none shows every mod.</summary>
    public GroupFilterViewModel GroupFilter { get; } = new();

    /// <summary>
    /// Whether dragging rows re-orders the load order. Off by default: position <em>is</em> priority
    /// here, so dragging is an edit to the load order, not a view preference, and it should take a
    /// deliberate act to arm it.
    /// </summary>
    [ObservableProperty] private bool _isReorderEnabled;

    /// <summary>Which column the list is ordered by. Priority is the load order itself.</summary>
    [ObservableProperty] private ModSortColumn _sortColumn = ModSortColumn.Priority;

    /// <summary>
    /// Ascending by default, which for Priority puts the lowest first — the load order the way MO2
    /// and Vortex show it. Direction is presentation only: the mount reads
    /// <see cref="IModInfo.Priority"/>, never the order of the rows.
    /// </summary>
    [ObservableProperty] private bool _sortAscending = true;

    /// <summary>
    /// Raised when the user picks an ordering, so it can be remembered for the next start. Not
    /// raised by the swap around reordering, which is the mode's doing and not a preference.
    /// </summary>
    public Action<ModSortColumn, bool>? SortPreferenceChanged { get; set; }

    /// <summary>
    /// Restores a remembered ordering, without reporting it back as a fresh choice.
    /// Ignored while reordering is armed, which owns the ordering for as long as it is on.
    /// </summary>
    public void ApplySavedSort(ModSortColumn column, bool ascending)
    {
        if (IsReorderEnabled) return;

        SortColumn    = column;
        SortAscending = ascending;
    }

    private (ModSortColumn Column, bool Ascending)? _sortBeforeReorder;

    partial void OnIsReorderEnabledChanged(bool value)
    {
        if (value)
        {
            _sortBeforeReorder = (SortColumn, SortAscending);
            SortColumn = ModSortColumn.Priority;
        }
        else if (_sortBeforeReorder is { } previous)
        {
            SortColumn    = previous.Column;
            SortAscending = previous.Ascending;
            _sortBeforeReorder = null;
        }
    }

    partial void OnSortColumnChanged(ModSortColumn value)
    {
        NotifySortIndicators();
        RebuildDisplayedMods();
    }

    partial void OnSortAscendingChanged(bool value)
    {
        NotifySortIndicators();
        RebuildDisplayedMods();
    }

    private void NotifySortIndicators()
    {
        OnPropertyChanged(nameof(PrioritySortIndicator));
        OnPropertyChanged(nameof(NameSortIndicator));
    }

    /// <summary>
    /// Handles a click on a column header: the same column flips direction, a different one becomes
    /// the sort. Ignored while reordering, since that mode owns the ordering.
    /// </summary>
    [RelayCommand]
    public void SortBy(ModSortColumn column)
    {
        if (IsReorderEnabled) return;

        if (SortColumn == column) SortAscending = !SortAscending;
        else { SortColumn = column; SortAscending = true; }

        SortPreferenceChanged?.Invoke(SortColumn, SortAscending);
    }

    public string PrioritySortIndicator => IndicatorFor(ModSortColumn.Priority);
    public string NameSortIndicator     => IndicatorFor(ModSortColumn.Name);

    private string IndicatorFor(ModSortColumn column) =>
        SortColumn != column ? string.Empty : SortAscending ? "▲" : "▼";

    public ObservableCollection<IModInfo> DisplayedMods { get; } = new();

    /// <summary>
    /// What the list actually shows: the displayed mods, with a <see cref="ModGroupHeader"/> above
    /// each run of them when the list is grouped. Mirrors <see cref="DisplayedMods"/> otherwise,
    /// move for move, so a drag can keep maintaining that one.
    /// </summary>
    public ObservableCollection<object> DisplayedRows { get; } = new();

    /// <summary>
    /// Whether the list is divided into sections by main group. Dragging orders the load order, and
    /// a section says nothing about it, so the two modes are exclusive: grouping disarms reordering.
    /// </summary>
    [ObservableProperty] private bool _isGrouped;

    partial void OnIsGroupedChanged(bool value)
    {
        if (value) IsReorderEnabled = false;
        RebuildRows();
    }

    /// <summary>
    /// Enabled count against the total, for the status bar. The enabled one leads because it is what
    /// a mount deploys; the total only says how much is sitting in the folder.
    /// </summary>
    public string ModCountSummary =>
        $"{AllMods.Count(m => m.IsEnabled && !m.IsOverwrite)} / {AllMods.Count(m => !m.IsOverwrite)} Mods";

    /// <summary>
    /// The master of the ✓ column: true when every listed mod is enabled, false when none is, null
    /// when the list is mixed. Setting it turns the whole listed set on or off.
    /// </summary>
    public bool? AllDisplayedEnabled
    {
        get
        {
            if (DisplayedMods.Count == 0) return false;
            if (DisplayedMods.All(m => m.IsEnabled)) return true;
            return DisplayedMods.Any(m => m.IsEnabled) ? null : false;
        }
        set
        {
            if (value is bool enabled) SetAllDisplayedEnabled(enabled);
        }
    }

    /// <summary>
    /// Every mod the list has selected, kept by the view. <see cref="SelectedMod"/> is the anchor
    /// among them — the one the inspector shows.
    /// </summary>
    public List<IModInfo> SelectedMods
    {
        get => _selectedMods;
        set
        {
            _selectedMods = value;
            OnPropertyChanged(nameof(HasManySelected));
            OnPropertyChanged(nameof(SelectionSummary));
            OnPropertyChanged(nameof(SelectionEnabledSummary));
            OnPropertyChanged(nameof(GroupsInUse));
        }
    }

    private List<IModInfo> _selectedMods = new();

    /// <summary>
    /// Whether the selection is worth speaking of as a group rather than as a mod. The inspector
    /// reads it: one mod is a mod, and five is a count.
    /// </summary>
    public bool HasManySelected => SelectedMods.Count > 1;

    public string SelectionSummary => $"{SelectedMods.Count} mods selected";

    public string SelectionEnabledSummary
    {
        get
        {
            var on = SelectedMods.Count(m => m.IsEnabled);
            return $"{on} enabled · {SelectedMods.Count - on} disabled";
        }
    }

    /// <summary>
    /// What a bulk action acts on: the selection, or the anchor alone when the list has no real
    /// selection to speak of. Never the displayed set — that is what the column header acts on, and
    /// confusing the two is how a menu item reaches a mod the user cannot see.
    /// </summary>
    public IReadOnlyList<IModInfo> ActionTargets =>
        SelectedMods.Count > 0 ? SelectedMods
        : SelectedMod != null  ? [SelectedMod]
        : [];

    private bool _isRebuilding;
    private bool _isDragging;

    partial void OnSearchTextChanged(string? value) => RebuildDisplayedMods();

    /// <summary>
    /// What the list has selected, which is a heading as readily as a mod. A heading names a group
    /// and owns nothing, so clicking one leaves the selected mod where it was.
    /// </summary>
    [ObservableProperty] private object? _selectedRow;

    partial void OnSelectedRowChanged(object? value)
    {
        if (value is IModInfo mod) SelectedMod = mod;
        else if (value is ModGroupHeader) SelectedRow = SelectedMod;
    }

    /// <summary>The mods that pass the search and the filter, in the order the list is sorted by.</summary>
    private List<IModInfo> Listed()
    {
        // Capture folders have a screen of their own. They stay in AllMods because that is what
        // gets mounted, and the user did not install them: a list of what he installed that
        // includes one invites him to delete it, and its files exist nowhere else.
        var query = AllMods.Where(m => !m.IsOverwrite);
        if (!string.IsNullOrWhiteSpace(SearchText))
            query = query.Where(m => m.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        if (GroupFilter.IsFiltering)
            query = query.Where(m => GroupFilter.Admits(m.Groups));
        IOrderedEnumerable<IModInfo> ordered = SortColumn switch
        {
            ModSortColumn.Name => SortAscending
                ? query.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                : query.OrderByDescending(m => m.Name, StringComparer.OrdinalIgnoreCase),

            _ => SortAscending
                ? query.OrderBy(m => m.Priority)
                : query.OrderByDescending(m => m.Priority),
        };

        if (SortColumn != ModSortColumn.Priority)
            ordered = ordered.ThenBy(m => m.Priority);

        return ordered.ToList();
    }

    public void RebuildDisplayedMods()
    {
        // A drag maintains DisplayedMods itself, one Move at a time. Rebuilding underneath it
        // would recreate every row container mid-gesture and make the next hit-test read a stale
        // row. EndDragReorder rebuilds once the gesture is over.
        if (_isDragging) return;

        // Ahead of the early-outs below: enabling a mod while the filter is showing everything
        // leaves the displayed rows identical, and the count still changed.
        OnPropertyChanged(nameof(ModCountSummary));
        OnPropertyChanged(nameof(AllDisplayedEnabled));

        var savedMod = SelectedMod;
        _isRebuilding = true;
        try
        {
            var result = Listed();

            if (result.Count != DisplayedMods.Count ||
                result.Where((mod, i) => !ReferenceEquals(mod, DisplayedMods[i])).Any())
            {
                DisplayedMods.Clear();
                foreach (var mod in result)
                    DisplayedMods.Add(mod);
            }
        }
        finally { _isRebuilding = false; }

        // Unconditional: the same mods in the same order still make different rows once a heading
        // names a group one of them just moved to.
        RebuildRows();

        if (savedMod != null && DisplayedMods.Contains(savedMod))
            SelectedMod = savedMod;
        OnPropertyChanged(nameof(DisplayedMods));

        // Again, now that the rows are the new ones: the master checkbox reads the displayed set, and
        // above it was still reading the previous one.
        OnPropertyChanged(nameof(AllDisplayedEnabled));
    }

    /// <summary>
    /// Lays the displayed mods out as rows: flat, or under a heading per main group. Sections are
    /// ordered by name and each mod falls under exactly one, which is what the main group is for.
    /// </summary>
    private void RebuildRows()
    {
        DisplayedRows.Clear();

        if (!IsGrouped)
        {
            foreach (var mod in DisplayedMods) DisplayedRows.Add(mod);
            return;
        }

        foreach (var section in DisplayedMods
                     .GroupBy(m => m.Group, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            DisplayedRows.Add(new ModGroupHeader(section.Key, section.Count()));
            foreach (var mod in section) DisplayedRows.Add(mod);
        }
    }

    /// <summary>
    /// Asks for what a group should be called instead, given its current name. Wired by the host,
    /// which owns the window a dialog needs. Unset, renaming does nothing.
    /// </summary>
    public Func<string, Task<string?>>? RequestGroupName;

    /// <summary>Asks whether a group should stop existing. Unset, nothing is dissolved.</summary>
    public Func<string, int, Task<bool>>? ConfirmGroupRemoval;

    /// <summary>
    /// Renames a group across every mod in it. Renaming onto a name already in use merges the two,
    /// which is what fixes an installation that has both "Textures" and "textures".
    /// </summary>
    [RelayCommand]
    private async Task RenameGroup(string? group)
    {
        if (string.IsNullOrWhiteSpace(group) || RequestGroupName == null) return;

        var asked = await RequestGroupName(group);
        if (string.IsNullOrWhiteSpace(asked) ||
            string.Equals(asked, group, StringComparison.Ordinal)) return;

        _state.ChangeTogether(() =>
        {
            foreach (var mod in ModsIn(group)) mod.RenameGroup(group, asked);
        });
    }

    /// <summary>
    /// Dissolves a group: every mod leaves it and stays installed. A mod left with no group at all
    /// falls back to no group rather than pointing at a group that is gone.
    /// </summary>
    [RelayCommand]
    private async Task DissolveGroup(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return;

        var affected = ModsIn(group);
        if (affected.Count == 0) return;

        if (ConfirmGroupRemoval != null && !await ConfirmGroupRemoval(group, affected.Count)) return;

        _state.ChangeTogether(() => { foreach (var mod in affected) mod.LeaveGroup(group); });
    }

    private List<IModInfo> ModsIn(string group) =>
        AllMods.Where(m => m.Groups.Contains(group, StringComparer.OrdinalIgnoreCase)).ToList();

    /// <summary>
    /// Moves the selection <paramref name="displayOffset"/> rows as drawn on screen.
    ///
    /// Deliberately expressed in displayed positions rather than AllMods indices. AllMods is stored
    /// highest-priority-first, and the rows may be drawn in either direction, so "up" in AllMods
    /// terms is not reliably up on screen. Translating through the row the user is actually moving
    /// past keeps the two from ever disagreeing, whichever way the list reads.
    /// </summary>
    private void MoveSelectionOnScreen(int displayOffset)
    {
        if (SelectedMod == null) return;

        int from = DisplayedMods.IndexOf(SelectedMod);
        int to   = from + displayOffset;
        if (from < 0 || to < 0 || to >= DisplayedMods.Count) return;

        _state.MoveMod(SelectedMod, DisplayedMods[to]);
    }

    [RelayCommand] private void MoveUp()   => MoveSelectionOnScreen(-1);
    [RelayCommand] private void MoveDown() => MoveSelectionOnScreen(+1);

    /// <summary>
    /// A checkbox on a selected row speaks for the whole selection: ticking one of five ticks five.
    /// A row outside the selection speaks only for itself.
    /// </summary>
    public void SetEnabledFromRow(IModInfo row, bool enabled)
    {
        IReadOnlyList<IModInfo> targets = SelectedMods.Contains(row) ? SelectedMods : [row];
        SetEnabled(targets, enabled);
    }

    private void SetEnabled(IReadOnlyList<IModInfo> mods, bool enabled) => _state.ChangeTogether(() =>
    {
        foreach (var mod in mods) mod.IsEnabled = enabled;
    });

    /// <summary>
    /// Turns on or off every mod the list is showing. A mod hidden by a filter or a search is left
    /// alone: nobody disables one without having laid eyes on it.
    /// </summary>
    internal void SetAllDisplayedEnabled(bool enabled) => SetEnabled(DisplayedMods.ToList(), enabled);

    /// <summary>The mod being dragged, or null when none is.</summary>
    public IModInfo? DraggingMod { get; private set; }

    private IDisposable? _dragSaves;

    /// <summary>Starts a drag: rows reorder as the pointer moves, and the order is saved once at the end.</summary>
    public void BeginDragReorder(IModInfo mod)
    {
        _dragSaves?.Dispose();
        _dragSaves  = _state.HoldSaves();
        DraggingMod = mod;
        _isDragging = true;
    }

    /// <summary>
    /// Moves the dragged mod to where <paramref name="target"/> is. Its row is moved in place rather
    /// than the list rebuilt, which keeps every row container alive for the rest of the gesture.
    /// </summary>
    public void DragOver(IModInfo target)
    {
        if (DraggingMod is not { } dragged || ReferenceEquals(dragged, target)) return;

        _state.MoveMod(dragged, target);

        int from = DisplayedMods.IndexOf(dragged);
        int to   = Listed().IndexOf(dragged);
        if (from < 0 || to < 0 || from == to) return;

        DisplayedMods.Move(from, to);
        DisplayedRows.Move(from, to);
    }

    /// <summary>Ends the drag and saves the order it produced.</summary>
    public void EndDragReorder()
    {
        DraggingMod = null;
        _isDragging = false;
        Refresh();

        _dragSaves?.Dispose();
        _dragSaves = null;
    }
}
