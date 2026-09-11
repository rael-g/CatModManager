using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.Core.Models;

namespace CatModManager.Ui.ViewModels;

public partial class ModListViewModel : ObservableObject
{
    // Callbacks wired by MainWindowViewModel
    public Action?           AutoSave         { get; set; }
    public Func<IDisposable>? SuppressAutoSave { get; set; }
    public Action?           SyncActiveMods   { get; set; }

    /// <summary>Raised when SelectedMod changes. Subscribed by ModInspectorViewModel and MainWindowViewModel.</summary>
    public event Action<Mod?>? SelectedModChanged;

    [ObservableProperty] private ObservableCollection<Mod> _allMods = new();
    [ObservableProperty] private string? _searchText;
    [ObservableProperty] private string _selectedCategory = "All";
    [ObservableProperty] private Mod? _selectedMod;

    /// <summary>
    /// Whether dragging rows re-orders the load order. Off by default: position <em>is</em> priority
    /// here, so dragging is an edit to the load order, not a view preference, and it should take a
    /// deliberate act to arm it.
    /// </summary>
    [ObservableProperty] private bool _isReorderEnabled;

    /// <summary>
    /// Hides disabled mods. A filter, not a sort — it changes which rows exist on screen, so the
    /// row you drag past may not be the row directly below in the real load order.
    /// </summary>
    [ObservableProperty] private bool _showOnlyEnabled;

    partial void OnShowOnlyEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(EnabledFilterIndicator));
        RebuildDisplayedMods();
    }

    /// <summary>Marks the ✓ header while the list is filtered, so hidden rows are never a surprise.</summary>
    public string EnabledFilterIndicator => ShowOnlyEnabled ? "•" : string.Empty;

    [RelayCommand]
    public void ToggleEnabledFilter() => ShowOnlyEnabled = !ShowOnlyEnabled;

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
            // Dragging only means something while the screen shows the priority order itself.
            // Sorted by name, a drop position maps to no particular priority at all.
            //
            // The direction is left alone: both reorder paths move a row relative to the row it
            // passes, so they read the same either way, and flipping the list out from under the
            // pointer is how a drag lands on the wrong end.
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
        OnPropertyChanged(nameof(CategorySortIndicator));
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
    public string CategorySortIndicator => IndicatorFor(ModSortColumn.Category);

    private string IndicatorFor(ModSortColumn column) =>
        SortColumn != column ? string.Empty : SortAscending ? "▲" : "▼";

    public ObservableCollection<string> Categories    { get; } = new() { "All", "Uncategorized" };
    public ObservableCollection<Mod>    DisplayedMods { get; } = new();

    /// <summary>
    /// Enabled count against the total, for the status bar. The enabled one leads because it is what
    /// a mount deploys; the total only says how much is sitting in the folder.
    /// </summary>
    public string ModCountSummary => $"{AllMods.Count(m => m.IsEnabled)} / {AllMods.Count} Mods";

    public System.Collections.Generic.List<Mod> SelectedMods { get; set; } = new();

    private bool _isRebuilding;
    private bool _isDragging;
    private int  _updateSuppressCount;

    public ModListViewModel()
    {
        AllMods.CollectionChanged += OnAllModsChanged;
    }

    public IDisposable SuppressUpdates()
    {
        _updateSuppressCount++;
        return new UpdateSuppressor(this);
    }

    private void EndSuppress()
    {
        _updateSuppressCount = Math.Max(0, _updateSuppressCount - 1);
        if (_updateSuppressCount == 0)
        {
            UpdatePriorities();
            UpdateCategories();
            RebuildDisplayedMods();
        }
    }

    // ── Property changed handlers ─────────────────────────────────────────────

    partial void OnSearchTextChanged(string? value)    => RebuildDisplayedMods();
    partial void OnSelectedCategoryChanged(string value) => RebuildDisplayedMods();

    partial void OnSelectedModChanged(Mod? value)
    {
        if (_isRebuilding || _updateSuppressCount > 0) return;
        SelectedModChanged?.Invoke(value);
    }

    // ── Public API ────────────────────────────────────────────────────────────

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

        var savedMod = SelectedMod;
        _isRebuilding = true;
        try
        {
            var query = AllMods.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(SearchText))
                query = query.Where(m => m.Name.Contains(SearchText, System.StringComparison.OrdinalIgnoreCase));
            if (SelectedCategory != "All")
                query = query.Where(m => m.Category == SelectedCategory);
            if (ShowOnlyEnabled)
                query = query.Where(m => m.IsEnabled);
            // Priority always breaks ties, so mods sharing a name or category keep a stable,
            // meaningful order instead of shuffling between rebuilds.
            IOrderedEnumerable<Mod> ordered = SortColumn switch
            {
                ModSortColumn.Name => SortAscending
                    ? query.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                    : query.OrderByDescending(m => m.Name, StringComparer.OrdinalIgnoreCase),

                ModSortColumn.Category => SortAscending
                    ? query.OrderBy(m => m.Category, StringComparer.OrdinalIgnoreCase)
                    : query.OrderByDescending(m => m.Category, StringComparer.OrdinalIgnoreCase),

                _ => SortAscending
                    ? query.OrderBy(m => m.Priority)
                    : query.OrderByDescending(m => m.Priority),
            };

            if (SortColumn != ModSortColumn.Priority)
                ordered = ordered.ThenBy(m => m.Priority);

            var result = ordered.ToList();

            // Nothing to do when the list already reads this way, and "nothing to do" has to mean
            // not touching the collection at all. Clearing and refilling with the same rows still
            // tears down and recreates every container, which is visible: right after a drag the
            // order is already correct, so this ran as a pure no-op and yet made an unrelated row
            // flash its hover colour as the recycled containers settled.
            if (result.Count == DisplayedMods.Count &&
                !result.Where((mod, i) => !ReferenceEquals(mod, DisplayedMods[i])).Any())
                return;

            DisplayedMods.Clear();
            foreach (var mod in result)
                DisplayedMods.Add(mod);
        }
        finally { _isRebuilding = false; }

        if (savedMod != null && DisplayedMods.Contains(savedMod))
            SelectedMod = savedMod;
        OnPropertyChanged(nameof(DisplayedMods));
    }

    /// <summary>
    /// Rebuilds the category filter from the mods currently in the list: "All", then every category
    /// in use, sorted. A category nobody uses anymore goes away, and if it was the one selected the
    /// filter falls back to "All" rather than leaving the list showing nothing.
    /// </summary>
    public void UpdateCategories()
    {
        var wanted = AllMods.Select(m => m.Category)
                            .Where(c => !string.IsNullOrWhiteSpace(c))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                            .Prepend("All")
                            .ToList();

        if (Categories.SequenceEqual(wanted, StringComparer.Ordinal)) return;

        string selected = SelectedCategory;
        Categories.Clear();
        foreach (var cat in wanted) Categories.Add(cat);

        SelectedCategory = Categories.Contains(selected) ? selected : "All";
    }

    public void UpdatePriorities()
    {
        if (_updateSuppressCount > 0) return;

        // Index 0 = Highest Priority (Count - 1)
        // Last Index = Lowest Priority (0)
        for (int i = 0; i < AllMods.Count; i++)
            AllMods[i].Priority = AllMods.Count - 1 - i;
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

        // The far edge of the band as it stands: a mod joining goes under the ones pinned before it,
        // and one leaving goes over the ones that were never pinned.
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
            DisplayedMods.Move(shownFrom, shownTo);
    }

    /// <summary>Ends the drag, resyncs the view and persists the load order it produced.</summary>
    public void EndDragReorder()
    {
        if (DraggingMod is { } dragged) dragged.IsDragging = false;
        DraggingMod = null;
        _isDragging = false;

        // Filters and sorting were held off during the drag; settle the view against them now.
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

    // ── Commands ──────────────────────────────────────────────────────────────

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
    /// Bound to the displayed rows, not to <c>AllMods</c>: with a category or a search active, "all"
    /// means what the user can see. Reaching the hidden rows too would be a way to disable a mod
    /// without ever having laid eyes on it.
    /// </summary>
    [RelayCommand] private void EnableAllDisplayed()  => SetAllDisplayedEnabled(true);
    [RelayCommand] private void DisableAllDisplayed() => SetAllDisplayedEnabled(false);

    private void SetAllDisplayedEnabled(bool enabled)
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

    // ── Internal ──────────────────────────────────────────────────────────────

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
            UpdateCategories();
            RebuildDisplayedMods();
        }
    }

    private void OnModPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Mod.IsEnabled) or nameof(Mod.Priority) or nameof(Mod.Name) or nameof(Mod.Version) or nameof(Mod.Category))
        {
            if (e.PropertyName == nameof(Mod.IsEnabled)) SyncActiveMods?.Invoke();
            AutoSave?.Invoke();
            if (e.PropertyName == nameof(Mod.Category)) UpdateCategories();
            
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

    // Minimal IDisposable to satisfy 'using' when no suppressor is wired in tests.
    private sealed class NullDisposable : IDisposable
    {
        public static readonly NullDisposable Instance = new();
        public void Dispose() { }
    }
}
