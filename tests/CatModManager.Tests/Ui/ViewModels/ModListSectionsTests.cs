using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The list divided into sections by main group. Each mod falls under exactly one heading — that is
/// what the main group is for, and a mod in three groups appearing three times would undo it.
/// </summary>
public class ModListSectionsTests
{
    private static Mod InGroup(string name, string group, params string[] others)
    {
        var mod = new Mod(name, "/mods/" + name, 0, group);
        foreach (var other in others) mod.JoinGroup(other);
        return mod;
    }

    private static ModListViewModel Filled()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Sword", "Weapons"));
        vm.AllMods.Add(InGroup("Helmet", "Armour"));
        vm.AllMods.Add(InGroup("Bow", "Weapons", "My Collection"));
        return vm;
    }

    private static string[] Rows(ModListViewModel vm) =>
        vm.DisplayedRows.Select(r => r switch
        {
            ModGroupHeader header => $"[{header.Name} {header.Count}]",
            Mod mod               => mod.Name,
            _                     => "?",
        }).ToArray();

    [Fact]
    public void UngroupedTheRowsAreTheModsAndNothingElse()
    {
        var vm = Filled();

        Assert.Equal(["Bow", "Helmet", "Sword"], Rows(vm));
    }

    [Fact]
    public void GroupedEachRunOfModsGetsAHeading()
    {
        var vm = Filled();

        vm.IsGrouped = true;

        Assert.Equal(["[Armour 1]", "Helmet", "[Weapons 2]", "Bow", "Sword"], Rows(vm));
    }

    /// <summary>
    /// Bow is in Weapons and in My Collection. It belongs under one heading, the main one, or the
    /// count of what is installed stops matching the count of what is listed.
    /// </summary>
    [Fact]
    public void AModInSeveralGroupsIsListedOnce()
    {
        var vm = Filled();

        vm.IsGrouped = true;

        Assert.Single(vm.DisplayedRows.OfType<Mod>().Where(m => m.Name == "Bow"));
        Assert.DoesNotContain("[My Collection 1]", Rows(vm));
    }

    [Fact]
    public void GroupingTurnsReorderingOff()
    {
        var vm = Filled();
        vm.IsReorderEnabled = true;

        vm.IsGrouped = true;

        Assert.False(vm.IsReorderEnabled);
    }

    /// <summary>
    /// The filter narrows the mods, and the headings are drawn from what survived — a section for a
    /// group the filter just emptied would name a heading with nothing under it.
    /// </summary>
    [Fact]
    public void TheHeadingsFollowTheFilter()
    {
        var vm = Filled();
        vm.IsGrouped = true;

        vm.GroupFilter.Choices.Single(c => c.Name == "Armour").IsSelected = true;

        Assert.Equal(["[Armour 1]", "Helmet"], Rows(vm));
    }

    /// <summary>
    /// Moving a mod to another group has to move its row, and the same mods in the same order make
    /// a rebuild that compares them find nothing to do.
    /// </summary>
    [Fact]
    public void ChangingAMainGroupMovesTheRowUnderTheOtherHeading()
    {
        var vm = Filled();
        vm.IsGrouped = true;

        vm.AllMods.Single(m => m.Name == "Sword").Group = "Armour";

        Assert.Equal(["[Armour 2]", "Helmet", "Sword", "[Weapons 1]", "Bow"], Rows(vm));
    }

    [Fact]
    public void GoingBackToTheFlatListDropsTheHeadings()
    {
        var vm = Filled();
        vm.IsGrouped = true;

        vm.IsGrouped = false;

        Assert.Equal(["Bow", "Helmet", "Sword"], Rows(vm));
    }

    /// <summary>
    /// A heading names a group and owns nothing. Clicking one must not look like picking a mod, and
    /// must not clear the mod already picked.
    /// </summary>
    [Fact]
    public void SelectingAHeadingLeavesTheSelectedModAlone()
    {
        var vm = Filled();
        vm.IsGrouped = true;
        var sword = vm.AllMods.Single(m => m.Name == "Sword");
        vm.SelectedMod = sword;

        vm.SelectedRow = vm.DisplayedRows.OfType<ModGroupHeader>().First();

        Assert.Same(sword, vm.SelectedMod);
        Assert.Same(sword, vm.SelectedRow);
    }

    [Fact]
    public void SelectingAModRowSelectsTheMod()
    {
        var vm = Filled();
        var bow = vm.AllMods.Single(m => m.Name == "Bow");

        vm.SelectedRow = bow;

        Assert.Same(bow, vm.SelectedMod);
    }
}
