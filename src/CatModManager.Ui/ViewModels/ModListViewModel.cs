using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.Core.Models;

namespace CatModManager.Ui.ViewModels;

public partial class ModListViewModel : ObservableObject
{
    public Action?           AutoSave         { get; set; }
    public Func<IDisposable>? SuppressAutoSave { get; set; }
    public Action?           SyncActiveMods   { get; set; }

    /// <summary>Raised when SelectedMod changes. Subscribed by ModInspectorViewModel and MainWindowViewModel.</summary>
    public event Action<Mod?>? SelectedModChanged;

    [ObservableProperty] private ObservableCollection<Mod> _allMods = new();
    [ObservableProperty] private string? _searchText;
    [ObservableProperty] private Mod? _selectedMod;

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
    /// <see cref="Mod.Priority"/>, never the order of the rows.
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

    public ObservableCollection<Mod> DisplayedMods { get; } = new();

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
    /// The capture folders, which are shown on a screen of their own rather than among the mods.
    ///
    /// Kept here, and refreshed by the same pass that builds <see cref="DisplayedMods"/>, because
    /// what makes a row one of these is a flag written onto a mod already in the list — that is not
    /// a change to the collection, and nothing watching the collection ever hears about it.
    /// </summary>
    public ObservableCollection<Mod> Overrides { get; } = new();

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
    public List<Mod> SelectedMods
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

    private List<Mod> _selectedMods = new();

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

    /// <summary>The groups a bulk action can name, which are the ones some mod is already in.</summary>
    public IEnumerable<string> GroupsInUse => GroupFilter.Choices.Select(c => c.Name);

    /// <summary>What the group buttons in the selection summary act with.</summary>
    [ObservableProperty] private string? _groupDraft;

    /// <summary>
    /// What a bulk action acts on: the selection, or the anchor alone when the list has no real
    /// selection to speak of. Never the displayed set — that is what the column header acts on, and
    /// confusing the two is how a menu item reaches a mod the user cannot see.
    /// </summary>
    public IReadOnlyList<Mod> ActionTargets =>
        SelectedMods.Count > 0 ? SelectedMods
        : SelectedMod != null  ? [SelectedMod]
        : [];

    private bool _isRebuilding;
    private bool _isDragging;
    private int  _updateSuppressCount;

    public ModListViewModel()
    {
        AllMods.CollectionChanged += OnAllModsChanged;
        GroupFilter.Changed  += RebuildDisplayedMods;
        GroupFilter.Rename    = group => RenameGroupCommand.Execute(group);
        GroupFilter.Dissolve  = group => DissolveGroupCommand.Execute(group);
    }

    public IDisposable SuppressUpdates()
    {
        _updateSuppressCount++;
        return new UpdateSuppressor(this);
    }

    /// <summary>
    /// Runs <paramref name="change"/> with every mod it touches saved and redrawn once, when it
    /// returns. Changing nothing saves and redraws nothing.
    /// </summary>
    public T Batch<T>(Func<T> change)
    {
        var save    = AutoSave;
        var changed = false;

        AutoSave = () => changed = true;
        _updateSuppressCount++;
        try { return change(); }
        finally
        {
            if (changed) EndSuppress();
            else _updateSuppressCount--;

            AutoSave = save;
            if (changed) save?.Invoke();
        }
    }

    private void EndSuppress()
    {
        _updateSuppressCount = Math.Max(0, _updateSuppressCount - 1);
        if (_updateSuppressCount == 0)
        {
            UpdatePriorities();
            UpdateGroups();
            RebuildDisplayedMods();
        }
    }


    partial void OnSearchTextChanged(string? value) => RebuildDisplayedMods();

    partial void OnSelectedModChanged(Mod? value)
    {
        SelectedRow = value;

        if (_isRebuilding || _updateSuppressCount > 0) return;
        SelectedModChanged?.Invoke(value);
    }

    /// <summary>
    /// What the list has selected, which is a heading as readily as a mod. A heading names a group
    /// and owns nothing, so clicking one leaves the selected mod where it was.
    /// </summary>
    [ObservableProperty] private object? _selectedRow;

    partial void OnSelectedRowChanged(object? value)
    {
        if (value is Mod mod) SelectedMod = mod;
        else if (value is ModGroupHeader) SelectedRow = SelectedMod;
    }


    private void SyncOverrides()
    {
        var wanted = AllMods.Where(m => m.IsOverwrite).ToList();

        if (wanted.Count == Overrides.Count &&
            !wanted.Where((mod, i) => !ReferenceEquals(mod, Overrides[i])).Any())
            return;

        Overrides.Clear();
        foreach (var mod in wanted) Overrides.Add(mod);
    }

    public void RebuildDisplayedMods()
    {
        if (_updateSuppressCount > 0) return;

        // A drag maintains DisplayedMods itself, one Move at a time. Rebuilding underneath it
        // would recreate every row container mid-gesture and make the next hit-test read a stale
        // row. EndDragReorder rebuilds once the gesture is over.
        if (_isDragging) return;

        // Ahead of the early-outs below: enabling a mod while the filter is showing everything
        // leaves the displayed rows identical, and the count still changed.
        OnPropertyChanged(nameof(ModCountSummary));
        OnPropertyChanged(nameof(AllDisplayedEnabled));

        SyncOverrides();

        var savedMod = SelectedMod;
        _isRebuilding = true;
        try
        {
            // Capture folders have a screen of their own. They stay in AllMods because that is what
            // gets mounted, and the user did not install them: a list of what he installed that
            // includes one invites him to delete it, and its files exist nowhere else.
            var query = AllMods.Where(m => !m.IsOverwrite);
            if (!string.IsNullOrWhiteSpace(SearchText))
                query = query.Where(m => m.Name.Contains(SearchText, System.StringComparison.OrdinalIgnoreCase));
            if (GroupFilter.IsFiltering)
                query = query.Where(m => GroupFilter.Admits(m.Groups));
            IOrderedEnumerable<Mod> ordered = SortColumn switch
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

            var result = ordered.ToList();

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
    /// Offers the filter every group the list is actually using — each mod's whole membership, not
    /// just its main one.
    /// </summary>
    public void UpdateGroups()
    {
        GroupFilter.Sync(AllMods.SelectMany(m => m.Groups));
        OnPropertyChanged(nameof(GroupsInUse));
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

        using (SuppressUpdates())
            foreach (var mod in ModsIn(group)) mod.RenameGroup(group, asked);

        AutoSave?.Invoke();
    }

    /// <summary>
    /// Dissolves a group: every mod leaves it and stays installed. A mod left with no group at all
    /// falls back to <see cref="Mod.NoGroup"/> rather than pointing at a group that is gone.
    /// </summary>
    [RelayCommand]
    private async Task DissolveGroup(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return;

        var affected = ModsIn(group);
        if (affected.Count == 0) return;

        if (ConfirmGroupRemoval != null && !await ConfirmGroupRemoval(group, affected.Count)) return;

        using (SuppressUpdates())
            foreach (var mod in affected) mod.LeaveGroup(group);

        AutoSave?.Invoke();
    }

    /// <summary>
    /// Makes one group the main one for everything selected. A mod not in the group joins it, which
    /// is what makes this a one-step answer to "these five are weapons".
    /// </summary>
    [RelayCommand]
    private void SetMainGroupOnSelection(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return;

        using (SuppressUpdates())
            foreach (var mod in ActionTargets) mod.Group = group;

        AutoSave?.Invoke();
    }

    /// <summary>Puts everything selected in a group, leaving each mod's main group alone.</summary>
    [RelayCommand]
    private void JoinGroupOnSelection(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return;

        using (SuppressUpdates())
            foreach (var mod in ActionTargets) mod.JoinGroup(group);

        AutoSave?.Invoke();
    }

    /// <summary>Takes everything selected out of a group.</summary>
    [RelayCommand]
    private void LeaveGroupOnSelection(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return;

        using (SuppressUpdates())
            foreach (var mod in ActionTargets) mod.LeaveGroup(group);

        AutoSave?.Invoke();
    }

    /// <summary>
    /// Names a group that does not exist yet and makes it the main one for everything selected.
    /// Creating from here is what saves opening each mod to type the same word.
    /// </summary>
    [RelayCommand]
    private async Task SetNewMainGroupOnSelection()
    {
        if (RequestGroupName == null || ActionTargets.Count == 0) return;

        var asked = await RequestGroupName(string.Empty);
        if (!string.IsNullOrWhiteSpace(asked)) SetMainGroupOnSelection(asked);
    }

    /// <summary>Turns everything selected on or off, which the column header cannot do.</summary>
    [RelayCommand]
    private void SetSelectionEnabled(string? enabled)
    {
        var wanted = string.Equals(enabled, bool.TrueString, StringComparison.OrdinalIgnoreCase);

        SetEnabled(ActionTargets, wanted);
    }

    private List<Mod> ModsIn(string group) =>
        AllMods.Where(m => m.Groups.Contains(group, StringComparer.OrdinalIgnoreCase)).ToList();

    public void UpdatePriorities()
    {
        if (_updateSuppressCount > 0) return;

        for (int i = 0; i < AllMods.Count; i++)
            AllMods[i].Priority = AllMods.Count - 1 - i;
    }

    /// <summary>
    /// Rearranges the given mods into the given order, leaving every other mod where it is.
    ///
    /// Only the slots those mods already hold are refilled, which is what lets something that sorts
    /// one kind of file — a plugin ordering the plugins, say — reorder that kind without disturbing
    /// the rest of the list. Anything named that is not in the list, or named a second time, is
    /// skipped. The pinned band is restored afterwards, so this cannot pin or unpin anything.
    /// </summary>
    public void ApplyLoadOrder(IEnumerable<Mod> ordered)
    {
        var wanted = new List<Mod>();
        var seen   = new HashSet<Mod>();

        foreach (var mod in ordered)
            if (AllMods.Contains(mod) && seen.Add(mod)) wanted.Add(mod);

        var slots = wanted.Select(m => AllMods.IndexOf(m)).OrderBy(i => i).ToList();
        if (slots.Count == 0) return;

        var target = AllMods.ToList();
        for (int i = 0; i < slots.Count; i++) target[slots[i]] = wanted[i];
        if (target.SequenceEqual(AllMods)) return;

        using (SuppressAutoSave?.Invoke() ?? NullDisposable.Instance)
        {
            for (int i = 0; i < target.Count; i++)
            {
                int from = AllMods.IndexOf(target[i]);
                if (from != i) AllMods.Move(from, i);
            }

            UpdatePriorities();
            EnforcePinnedBand();
        }

        RebuildDisplayedMods();
        AutoSave?.Invoke();
    }

    /// <summary>
    /// How many mods are held in the high-priority band, which is the prefix of <c>AllMods</c>.
    ///
    /// Read as an index it is also where the band ends: the first unpinned mod sits here.
    /// </summary>
    public int PinnedCount
    {
        get
        {
            int n = 0;
            while (n < AllMods.Count && AllMods[n].IsPinned) n++;
            return n;
        }
    }

    /// <summary>
    /// Restores the band after the list was filled from somewhere that does not know about it — a
    /// profile file, or a folder scan that just prepended what it found. Order within pinned and
    /// within unpinned is left exactly as it was.
    /// </summary>
    public void EnforcePinnedBand()
    {
        var banded = AllMods.Where(m => m.IsPinned).Concat(AllMods.Where(m => !m.IsPinned)).ToList();
        if (banded.SequenceEqual(AllMods)) return;

        for (int i = 0; i < banded.Count; i++)
        {
            int from = AllMods.IndexOf(banded[i]);
            if (from != i) AllMods.Move(from, i);
        }

        UpdatePriorities();
    }

    /// <summary>
    /// Adds a mod that was just installed at the top of the load order it is allowed to reach: above
    /// every unpinned mod, and below the pinned band unless it is pinned itself.
    ///
    /// Use this rather than inserting at zero, which lands above the band and is undone by the next
    /// load.
    /// </summary>
    public void InsertNewMod(Mod mod)
    {
        AllMods.Insert(mod.IsPinned ? 0 : PinnedCount, mod);
        UpdatePriorities();
    }

    /// <summary>
    /// Where a mod may actually land when something asks to move it to <paramref name="to"/>.
    ///
    /// A pinned mod stays inside the band and an unpinned one stays out of it, so a drop past the
    /// boundary settles against it rather than being refused. Dragging a pinned mod down into the
    /// middle of the list leaves it last among the pinned, which is as close to the position it
    /// asked for as the band can grant.
    /// </summary>
    private int Clamp(Mod mod, int to) =>
        mod.IsPinned ? Math.Min(to, PinnedCount - 1) : Math.Max(to, PinnedCount);

    /// <summary>
    /// Puts a mod in or out of the high-priority band, moving its row to the near edge of the band
    /// so the list keeps reading top to bottom.
    /// </summary>
    public void SetPinned(Mod mod, bool pinned)
    {
        if (mod.IsPinned == pinned) return;

        int from = AllMods.IndexOf(mod);
        if (from < 0) { mod.IsPinned = pinned; return; }

        int to = pinned ? PinnedCount : PinnedCount - 1;

        mod.IsPinned = pinned;

        using (SuppressAutoSave?.Invoke() ?? NullDisposable.Instance)
        {
            if (from != to) AllMods.Move(from, to);
            UpdatePriorities();
        }

        RebuildDisplayedMods();
        AutoSave?.Invoke();
    }

    /// <summary>The mod currently being dragged, so its row can show it. Null when nothing is.</summary>
    public Mod? DraggingMod { get; private set; }

    /// <summary>
    /// Starts a drag: rows will reorder live as the pointer moves, and the load order is written
    /// once at the end instead of on every step. Without this a single drag across ten rows would
    /// save the profile ten times.
    /// </summary>
    public void BeginDragReorder(Mod mod)
    {
        DraggingMod = mod;
        _isDragging = true;
        mod.IsDragging = true;
    }

    /// <summary>
    /// Moves a row mid-drag: same reordering as MoveMod, minus the save, and minus the rebuild.
    ///
    /// DisplayedMods is edited in place rather than rebuilt. A rebuild clears the collection and
    /// refills it, which makes the ListBox tear down and recreate every row container — and since
    /// UpdatePriorities touches every mod's Priority, and each of those raises a rebuild of its
    /// own, one drag step could rebuild the list dozens of times. Hit-testing the next DragOver
    /// then resolved against containers still carrying the previous step's mod, so the move went
    /// the opposite way: drag down one row and it climbed one, drag two and it climbed two.
    /// Moving the item keeps every container alive and keeps the two collections in agreement.
    /// </summary>
    public void DragOver(Mod target)
    {
        if (DraggingMod is not { } dragged || ReferenceEquals(dragged, target)) return;

        int allFrom = AllMods.IndexOf(dragged);
        int allTo   = AllMods.IndexOf(target);
        if (allFrom < 0 || allTo < 0) return;

        allTo = Clamp(dragged, allTo);
        if (allFrom == allTo) return;

        int shownFrom = DisplayedMods.IndexOf(dragged);
        int shownTo   = DisplayedMods.IndexOf(AllMods[allTo]);

        // Any change to AllMods triggers an AutoSave of its own, so the Move belongs inside the
        // suppression alongside UpdatePriorities. A drag across ten rows would otherwise rewrite
        // the profile ten times over, plus once per priority touched on the way.
        using (SuppressAutoSave?.Invoke() ?? NullDisposable.Instance)
        {
            AllMods.Move(allFrom, allTo);
            UpdatePriorities();
        }

        if (shownFrom >= 0 && shownTo >= 0 && shownFrom != shownTo)
        {
            DisplayedMods.Move(shownFrom, shownTo);
            DisplayedRows.Move(shownFrom, shownTo);
        }
    }

    /// <summary>Ends the drag, resyncs the view and persists the load order it produced.</summary>
    public void EndDragReorder()
    {
        if (DraggingMod is { } dragged) dragged.IsDragging = false;
        DraggingMod = null;
        _isDragging = false;

        RebuildDisplayedMods();
        AutoSave?.Invoke();
    }

    public void MoveMod(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= AllMods.Count || newIndex < 0 || newIndex >= AllMods.Count) return;

        newIndex = Clamp(AllMods[oldIndex], newIndex);
        if (oldIndex == newIndex) return;

        AllMods.Move(oldIndex, newIndex);
        using (SuppressAutoSave?.Invoke() ?? NullDisposable.Instance) UpdatePriorities();
        RebuildDisplayedMods();
        AutoSave?.Invoke();
    }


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

        MoveMod(AllMods.IndexOf(SelectedMod), AllMods.IndexOf(DisplayedMods[to]));
    }

    /// <summary>
    /// Turns on or off every mod the list is currently showing.
    ///
    /// Bound to the displayed rows, not to <c>AllMods</c>: with a group or a search active, "all"
    /// means what the user can see. Reaching the hidden rows too would be a way to disable a mod
    /// without ever having laid eyes on it.
    /// </summary>
    internal void SetAllDisplayedEnabled(bool enabled)
    {
        var affected = DisplayedMods.Where(m => m.IsEnabled != enabled).ToList();
        if (affected.Count == 0) return;

        using (SuppressAutoSave?.Invoke() ?? NullDisposable.Instance)
        using (SuppressUpdates())
            foreach (var mod in affected) mod.IsEnabled = enabled;

        AutoSave?.Invoke();
    }

    [RelayCommand] private void MoveUp()   => MoveSelectionOnScreen(-1);
    [RelayCommand] private void MoveDown() => MoveSelectionOnScreen(+1);


    private void OnAllModsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null) 
        {
            foreach (Mod mod in e.NewItems) mod.PropertyChanged += OnModPropertyChanged;
            if (_updateSuppressCount == 0) UpdatePriorities();
        }
        if (e.OldItems != null) foreach (Mod mod in e.OldItems) mod.PropertyChanged -= OnModPropertyChanged;
        
        SyncActiveMods?.Invoke();
        AutoSave?.Invoke();
        if (_updateSuppressCount == 0)
        {
            UpdateGroups();
            RebuildDisplayedMods();
        }
    }

    /// <summary>
    /// A checkbox on a selected row speaks for the whole selection: ticking one of five ticks five.
    /// A row outside the selection speaks only for itself.
    /// </summary>
    public void SetEnabledFromRow(Mod row, bool enabled)
    {
        IReadOnlyList<Mod> targets = SelectedMods.Contains(row) ? SelectedMods : [row];
        SetEnabled(targets, enabled);
    }

    private void SetEnabled(IReadOnlyList<Mod> mods, bool enabled) => Batch(() =>
    {
        foreach (var mod in mods) mod.IsEnabled = enabled;
        return true;
    });

    private void OnModPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Mod.IsEnabled) or nameof(Mod.Priority) or nameof(Mod.Name)
                           or nameof(Mod.Version) or nameof(Mod.Group) or nameof(Mod.Groups))
        {
            if (e.PropertyName == nameof(Mod.IsEnabled))
            {
                OnPropertyChanged(nameof(SelectionEnabledSummary));
                SyncActiveMods?.Invoke();
            }
            AutoSave?.Invoke();
            if (e.PropertyName is nameof(Mod.Group) or nameof(Mod.Groups)) UpdateGroups();

            if (_updateSuppressCount == 0) RebuildDisplayedMods();
        }
    }

    private class UpdateSuppressor : IDisposable
    {
        private readonly ModListViewModel _vm;
        public UpdateSuppressor(ModListViewModel vm) => _vm = vm;
        public void Dispose() => _vm.DisposeUpdateSuppressor();
    }

    private void DisposeUpdateSuppressor() => EndSuppress();

    private sealed class NullDisposable : IDisposable
    {
        public static readonly NullDisposable Instance = new();
        public void Dispose() { }
    }
}
