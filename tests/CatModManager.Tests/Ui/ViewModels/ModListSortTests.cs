using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// Sorting is a view concern here, but the view it changes is the load order, so the boundary has
/// to be exact: re-sorting must never re-rank a mod, and it must never be possible to drag while
/// looking at an order that dragging cannot express.
/// </summary>
public class ModListSortTests
{
    private static ModListViewModel Build()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(new Mod("Zebra",  "/mods/z", 0) { Category = "Gameplay" });
        vm.AllMods.Add(new Mod("apple",  "/mods/a", 0) { Category = "Visuals"  });
        vm.AllMods.Add(new Mod("Middle", "/mods/m", 0) { Category = "Audio"    });
        vm.UpdatePriorities();
        vm.RebuildDisplayedMods();
        return vm;
    }

    /// <summary>
    /// The list opens on the load order with the lowest priority first, which is how MO2 and Vortex
    /// present it. Only the opening state: a remembered choice replaces it before anything is shown.
    /// </summary>
    [Fact]
    public void DefaultsToPriorityLowestFirst()
    {
        var vm = Build();

        Assert.Equal(ModSortColumn.Priority, vm.SortColumn);
        Assert.True(vm.SortAscending);
        Assert.Equal(vm.DisplayedMods.OrderBy(m => m.Priority), vm.DisplayedMods);
    }

    [Fact]
    public void ClickingTheSameColumnFlipsDirection()
    {
        var vm = Build();

        vm.SortByCommand.Execute(ModSortColumn.Priority);
        Assert.False(vm.SortAscending);

        vm.SortByCommand.Execute(ModSortColumn.Priority);
        Assert.True(vm.SortAscending);
    }

    [Fact]
    public void ClickingANewColumnStartsAscending()
    {
        var vm = Build();
        vm.SortByCommand.Execute(ModSortColumn.Priority);   // flipped to descending

        vm.SortByCommand.Execute(ModSortColumn.Name);

        Assert.Equal(ModSortColumn.Name, vm.SortColumn);
        Assert.True(vm.SortAscending);
    }

    [Fact]
    public void SortsByNameCaseInsensitively()
    {
        var vm = Build();

        vm.SortByCommand.Execute(ModSortColumn.Name);

        // Ordinal ordering would put "Zebra" before "apple" — uppercase sorts first.
        Assert.Equal(new[] { "apple", "Middle", "Zebra" }, vm.DisplayedMods.Select(m => m.Name));
    }

    [Fact]
    public void SortingNeverChangesAnyPriority()
    {
        var vm = Build();
        var before = vm.AllMods.ToDictionary(m => m.Name, m => m.Priority);

        vm.SortByCommand.Execute(ModSortColumn.Name);
        vm.SortByCommand.Execute(ModSortColumn.Name);
        vm.SortByCommand.Execute(ModSortColumn.Category);

        // Looking at the list a different way must not decide who wins a file conflict.
        Assert.Equal(before, vm.AllMods.ToDictionary(m => m.Name, m => m.Priority));
    }

    [Fact]
    public void ReorderMode_ForcesThePriorityColumn_AndIgnoresHeaderClicks()
    {
        var vm = Build();
        vm.SortByCommand.Execute(ModSortColumn.Name);

        vm.IsReorderEnabled = true;

        Assert.Equal(ModSortColumn.Priority, vm.SortColumn);

        // A drop position means nothing under a name sort, so the headers stop responding.
        vm.SortByCommand.Execute(ModSortColumn.Category);
        Assert.Equal(ModSortColumn.Priority, vm.SortColumn);
    }

    /// <summary>
    /// Entering reorder mode must not turn the list upside down. Both directions express a drop
    /// equally well, and flipping the rows out from under the pointer is how a drag lands on the
    /// wrong end of the list.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReorderMode_KeepsTheDirectionYouWereReading(bool ascending)
    {
        var vm = Build();
        vm.SortAscending = ascending;
        var before = vm.DisplayedMods.ToList();

        vm.IsReorderEnabled = true;

        Assert.Equal(ascending, vm.SortAscending);
        Assert.Equal(before, vm.DisplayedMods);
    }

    [Fact]
    public void LeavingReorderMode_RestoresTheSortYouHadBefore()
    {
        var vm = Build();
        vm.SortByCommand.Execute(ModSortColumn.Name);
        vm.SortByCommand.Execute(ModSortColumn.Name);   // descending

        vm.IsReorderEnabled = true;
        vm.IsReorderEnabled = false;

        Assert.Equal(ModSortColumn.Name, vm.SortColumn);
        Assert.False(vm.SortAscending);
    }

    [Fact]
    public void IndicatorMarksOnlyTheActiveColumn()
    {
        var vm = Build();

        vm.SortByCommand.Execute(ModSortColumn.Name);

        Assert.Equal("▲", vm.NameSortIndicator);
        Assert.Equal("", vm.PrioritySortIndicator);
        Assert.Equal("", vm.CategorySortIndicator);

        vm.SortByCommand.Execute(ModSortColumn.Name);
        Assert.Equal("▼", vm.NameSortIndicator);
    }

    // ── Remembering the choice ────────────────────────────────────────────────

    /// <summary>
    /// Every ordering the user picks is reported, including the flip of a column already active —
    /// direction is half the choice, and remembering the column alone brings back the wrong list.
    /// </summary>
    [Fact]
    public void PickingAnOrderingReportsIt()
    {
        var vm = Build();
        var seen = new List<(ModSortColumn Column, bool Ascending)>();
        vm.SortPreferenceChanged = (c, a) => seen.Add((c, a));

        vm.SortByCommand.Execute(ModSortColumn.Name);
        vm.SortByCommand.Execute(ModSortColumn.Name);

        Assert.Equal([(ModSortColumn.Name, true), (ModSortColumn.Name, false)], seen);
    }

    /// <summary>
    /// Arming and disarming reorder moves the sort twice on its own. Reporting either move would
    /// overwrite the user's stored choice with one they never made.
    /// </summary>
    [Fact]
    public void ReorderModeReportsNothing()
    {
        var vm = Build();
        vm.SortByCommand.Execute(ModSortColumn.Name);

        int reports = 0;
        vm.SortPreferenceChanged = (_, _) => reports++;

        vm.IsReorderEnabled = true;
        vm.IsReorderEnabled = false;

        Assert.Equal(0, reports);
    }

    /// <summary>
    /// Restoring is not a choice either: it must not be written straight back out, and it must not
    /// disturb a reorder already under way.
    /// </summary>
    [Fact]
    public void ApplySavedSortRestoresWithoutReporting()
    {
        var vm = Build();
        int reports = 0;
        vm.SortPreferenceChanged = (_, _) => reports++;

        vm.ApplySavedSort(ModSortColumn.Category, ascending: false);

        Assert.Equal(ModSortColumn.Category, vm.SortColumn);
        Assert.False(vm.SortAscending);
        Assert.Equal(0, reports);
    }

    [Fact]
    public void ApplySavedSortIsIgnoredWhileReordering()
    {
        var vm = Build();
        vm.IsReorderEnabled = true;

        vm.ApplySavedSort(ModSortColumn.Name, ascending: false);

        Assert.Equal(ModSortColumn.Priority, vm.SortColumn);
    }
}
