using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using CatModManager.Core.Models;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// The mods of the open profile in load order, highest priority first. It keeps their priorities in
/// step with their positions, holds the pinned ones on top, and has every change saved. How they are
/// shown is somebody else's: a screen reads them through the SDK.
/// </summary>
public sealed class ModLibrary
{
    public ObservableCollection<Mod> AllMods { get; } = new();

    /// <summary>Raised when the list, its order or a mod in it changed, once per run of changes.</summary>
    public event Action? Changed;

    public Action?            AutoSave         { get; set; }
    public Func<IDisposable>? SuppressAutoSave { get; set; }
    public Action?            SyncActiveMods   { get; set; }

    /// <summary>Told when a mod in the list is given another mount point.</summary>
    public Action<Mod>? MountPointChanged { get; set; }

    private int  _updateSuppressCount;
    private int  _savesHeld;
    private int  _savesAsked;
    private bool _saveOwed;

    public ModLibrary() => AllMods.CollectionChanged += OnAllModsChanged;

    private void Save()
    {
        _savesAsked++;
        if (_savesHeld > 0) _saveOwed = true;
        else AutoSave?.Invoke();
    }

    /// <summary>Saves whatever changes until it is disposed once, at the end.</summary>
    public IDisposable HoldSaves()
    {
        _savesHeld++;
        return new AtEnd(() =>
        {
            if (--_savesHeld > 0 || !_saveOwed) return;
            _saveOwed = false;
            AutoSave?.Invoke();
        });
    }

    /// <summary>Says nothing changed until it is disposed, and then says it once.</summary>
    public IDisposable SuppressUpdates()
    {
        _updateSuppressCount++;
        return new AtEnd(EndSuppress);
    }

    /// <summary>
    /// Runs <paramref name="change"/> with every mod it touches saved and announced once, when it
    /// returns. Changing nothing does neither.
    /// </summary>
    public T Batch<T>(Func<T> change)
    {
        using var held = HoldSaves();
        int before = _savesAsked;

        _updateSuppressCount++;
        try { return change(); }
        finally
        {
            if (_savesAsked != before) EndSuppress();
            else _updateSuppressCount--;
        }
    }

    private void EndSuppress()
    {
        _updateSuppressCount--;
        UpdatePriorities();
        NotifyChanged();
    }

    /// <summary>
    /// Announces a change the library cannot see for itself. Changes to the list and to its mods
    /// are announced without it.
    /// </summary>
    public void NotifyChanged()
    {
        if (_updateSuppressCount == 0) Changed?.Invoke();
    }

    public void UpdatePriorities()
    {
        if (_updateSuppressCount > 0) return;

        _updateSuppressCount++;
        try
        {
            for (int i = 0; i < AllMods.Count; i++)
                AllMods[i].Priority = AllMods.Count - 1 - i;
        }
        finally { _updateSuppressCount--; }
    }

    /// <summary>
    /// Moves a mod to the place another one holds, shifting every mod in between. It stops at the
    /// edge of the pinned band rather than crossing it.
    /// </summary>
    public void MoveMod(Mod mod, Mod onto)
    {
        int from = AllMods.IndexOf(mod);
        int to   = AllMods.IndexOf(onto);
        if (from < 0 || to < 0) return;

        to = Clamp(mod, to);
        if (from == to) return;

        _updateSuppressCount++;
        try
        {
            using (SuppressAutoSave?.Invoke() ?? Nothing.Instance) AllMods.Move(from, to);
        }
        finally { _updateSuppressCount--; }

        using (SuppressAutoSave?.Invoke() ?? Nothing.Instance) UpdatePriorities();
        NotifyChanged();
        Save();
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

        using (SuppressAutoSave?.Invoke() ?? Nothing.Instance)
        {
            for (int i = 0; i < target.Count; i++)
            {
                int from = AllMods.IndexOf(target[i]);
                if (from != i) AllMods.Move(from, i);
            }

            UpdatePriorities();
            EnforcePinnedBand();
        }

        NotifyChanged();
        Save();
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

        using (SuppressAutoSave?.Invoke() ?? Nothing.Instance)
        {
            if (from != to) AllMods.Move(from, to);
            UpdatePriorities();
        }

        NotifyChanged();
        Save();
    }

    private void OnAllModsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (Mod mod in e.OldItems) mod.PropertyChanged -= OnModPropertyChanged;
        if (e.NewItems != null)
        {
            foreach (Mod mod in e.NewItems) mod.PropertyChanged += OnModPropertyChanged;
            UpdatePriorities();
        }

        SyncActiveMods?.Invoke();
        Save();
        NotifyChanged();
    }

    private void OnModPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Mod.MountPointId) && sender is Mod moved)
        {
            MountPointChanged?.Invoke(moved);
            SyncActiveMods?.Invoke();
            Save();
        }

        if (e.PropertyName is not (nameof(Mod.IsEnabled) or nameof(Mod.Priority) or nameof(Mod.Name)
                                or nameof(Mod.Version) or nameof(Mod.Group) or nameof(Mod.Groups))) return;

        if (e.PropertyName == nameof(Mod.IsEnabled)) SyncActiveMods?.Invoke();
        Save();
        NotifyChanged();
    }

    private sealed class AtEnd(Action run) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            run();
        }
    }

    private sealed class Nothing : IDisposable
    {
        public static readonly Nothing Instance = new();
        public void Dispose() { }
    }
}
