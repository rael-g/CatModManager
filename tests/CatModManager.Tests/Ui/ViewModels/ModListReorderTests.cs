using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// In this list position *is* priority, so anything that changes the displayed order risks silently
/// changing which mod wins a file conflict. These pin the two directions apart: what the user sees,
/// and what the conflict resolver reads.
/// </summary>
public class ModListReorderTests
{
    private static ModListViewModel WithMods(params string[] names)
    {
        var vm = new ModListViewModel();
        foreach (var n in names) vm.AllMods.Add(new Mod(n, $"/mods/{n}", 0));
        vm.UpdatePriorities();
        vm.RebuildDisplayedMods();
        return vm;
    }

    [Fact]
    public void ReorderMode_ShowsTheWinnerLast()
    {
        var vm = WithMods("A", "B", "C");

        vm.IsReorderEnabled = true;

        Assert.Equal(new[] { "C", "B", "A" }, vm.DisplayedMods.Select(m => m.Name));
        Assert.Equal(vm.DisplayedMods.Max(m => m.Priority), vm.DisplayedMods.Last().Priority);
    }

    [Fact]
    public void TogglingReorder_DoesNotChangeAnyPriority()
    {
        var vm = WithMods("A", "B", "C");
        var before = vm.AllMods.ToDictionary(m => m.Name, m => m.Priority);

        vm.IsReorderEnabled = true;
        vm.IsReorderEnabled = false;

        Assert.Equal(before, vm.AllMods.ToDictionary(m => m.Name, m => m.Priority));
    }

    [Fact]
    public void TurningReorderOff_RestoresThePreviousSort()
    {
        var vm = WithMods("A", "B", "C");
        var before = vm.DisplayedMods.Select(m => m.Name).ToArray();

        vm.IsReorderEnabled = true;
        vm.IsReorderEnabled = false;

        Assert.Equal(before, vm.DisplayedMods.Select(m => m.Name));
    }

    [Fact]
    public void MoveUp_MovesTheRowUpOnScreen_UnderEitherSortDirection()
    {
        foreach (bool ascending in new[] { false, true })
        {
            var vm = WithMods("A", "B", "C");
            vm.SortAscending = ascending;

            var middle = vm.DisplayedMods[1];
            vm.SelectedMod = middle;
            vm.MoveUpCommand.Execute(null);

            Assert.Equal(0, vm.DisplayedMods.IndexOf(middle));
        }
    }

    [Fact]
    public void MoveDown_MovesTheRowDownOnScreen_UnderEitherSortDirection()
    {
        foreach (bool ascending in new[] { false, true })
        {
            var vm = WithMods("A", "B", "C");
            vm.SortAscending = ascending;

            var middle = vm.DisplayedMods[1];
            vm.SelectedMod = middle;
            vm.MoveDownCommand.Execute(null);

            Assert.Equal(2, vm.DisplayedMods.IndexOf(middle));
        }
    }

    [Fact]
    public void MovingARow_ChangesWhoWins()
    {
        var vm = WithMods("A", "B", "C");
        vm.IsReorderEnabled = true;

        var top = vm.DisplayedMods.First();
        vm.SelectedMod = top;
        vm.MoveDownCommand.Execute(null);
        vm.MoveDownCommand.Execute(null);

        Assert.Same(top, vm.DisplayedMods.Last());
        Assert.Equal(vm.AllMods.Max(m => m.Priority), top.Priority);
    }
}
