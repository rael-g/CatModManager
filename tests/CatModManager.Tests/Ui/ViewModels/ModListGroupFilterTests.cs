using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The group filter is derived from the mods in the list, not accumulated as they arrive — a
/// list filled without going through the code that happened to remember to refresh it still has to
/// offer the groups it contains.
/// </summary>
public class ModListGroupFilterTests
{
    private static Mod InGroup(string name, string group, params string[] others)
    {
        var mod = new Mod(name, "/mods/" + name, 0, group);
        foreach (var other in others) mod.JoinGroup(other);
        return mod;
    }

    private static void Tick(ModListViewModel vm, params string[] groups)
    {
        foreach (var choice in vm.GroupFilter.Choices)
            choice.IsSelected = groups.Contains(choice.Name);
    }

    private static string[] Offered(ModListViewModel vm) =>
        vm.GroupFilter.Choices.Select(c => c.Name).ToArray();

    [Fact]
    public void FillingTheListOffersTheGroupsItContains()
    {
        var vm = new ModListViewModel();

        vm.AllMods.Add(InGroup("Alpha", "Weapons"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));
        vm.AllMods.Add(InGroup("Gamma", "Weapons"));

        Assert.Equal(["Armour", "Weapons"], Offered(vm));
    }

    [Fact]
    public void AGroupAModJoinedIsOfferedTooAndNotOnlyItsMainOne()
    {
        var vm = new ModListViewModel();

        vm.AllMods.Add(InGroup("Alpha", "Weapons", "My Collection"));

        Assert.Equal(["My Collection", "Weapons"], Offered(vm));
    }

    [Fact]
    public void ALoadThatSuppressesUpdatesStillEndsWithTheGroups()
    {
        var vm = new ModListViewModel();

        using (vm.SuppressUpdates())
        {
            vm.AllMods.Add(InGroup("Alpha", "Weapons"));
            vm.AllMods.Add(InGroup("Beta", "Armour"));
        }

        Assert.Equal(["Armour", "Weapons"], Offered(vm));
    }

    [Fact]
    public void PromotingAGroupOffersItAlongsideTheOldMainOne()
    {
        var vm = new ModListViewModel();
        var mod = InGroup("Alpha", "Weapons");
        vm.AllMods.Add(mod);

        mod.Group = "Armour";

        Assert.Equal(["Armour", "Weapons"], Offered(vm));
    }

    [Fact]
    public void AGroupThatWentOutOfUseStopsFiltering()
    {
        var vm = new ModListViewModel();
        var mod = InGroup("Alpha", "Weapons");
        vm.AllMods.Add(InGroup("Beta", "Armour"));
        vm.AllMods.Add(mod);
        Tick(vm, "Weapons");

        vm.AllMods.Remove(mod);

        Assert.False(vm.GroupFilter.IsFiltering);
        Assert.Equal("Beta", Assert.Single(vm.DisplayedMods).Name);
    }

    [Fact]
    public void TickingNothingShowsEveryMod()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Alpha", "Weapons"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));

        Assert.Equal(2, vm.DisplayedMods.Count);
    }

    [Fact]
    public void FilteringByAGroupShowsOnlyThatGroup()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Alpha", "Weapons"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));

        Tick(vm, "Weapons");

        Assert.Equal("Alpha", Assert.Single(vm.DisplayedMods).Name);
    }

    [Fact]
    public void AModIsShownForAGroupItJoinedAsWellAsItsMainOne()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Alpha", "Weapons", "My Collection"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));

        Tick(vm, "My Collection");

        Assert.Equal("Alpha", Assert.Single(vm.DisplayedMods).Name);
    }

    [Fact]
    public void TwoTickedGroupsShowTheModsInEitherOfThem()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Alpha", "Weapons"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));
        vm.AllMods.Add(InGroup("Gamma", "Quests"));

        Tick(vm, "Weapons", "Armour");

        Assert.Equal(["Alpha", "Beta"], vm.DisplayedMods.Select(m => m.Name).Order());
    }

    /// <summary>
    /// A collection is a group like any other, so "the animation mods in my collection" is an
    /// intersection. Asking for it with the union rule answers the whole collection instead.
    /// </summary>
    [Fact]
    public void MatchingAllShowsOnlyTheModsInEveryTickedGroup()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Alpha", "Animations", "My Collection"));
        vm.AllMods.Add(InGroup("Beta", "Animations"));
        vm.AllMods.Add(InGroup("Gamma", "Weapons", "My Collection"));

        Tick(vm, "Animations", "My Collection");
        vm.GroupFilter.MatchAll = true;

        Assert.Equal("Alpha", Assert.Single(vm.DisplayedMods).Name);
    }

    [Fact]
    public void ClearingTheFilterBringsEveryModBack()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Alpha", "Weapons"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));
        Tick(vm, "Weapons");

        vm.GroupFilter.ClearSelectionCommand.Execute(null);

        Assert.Equal(2, vm.DisplayedMods.Count);
    }

    /// <summary>
    /// Searching narrows what the filter offers. Unticking what scrolled out of sight would change
    /// the list the user is looking at as a side effect of typing.
    /// </summary>
    [Fact]
    public void SearchingTheGroupsDoesNotUntickTheHiddenOnes()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Alpha", "Weapons"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));
        Tick(vm, "Weapons");

        vm.GroupFilter.SearchText = "Arm";

        Assert.Equal(["Armour"], vm.GroupFilter.VisibleChoices.Select(c => c.Name));
        Assert.Equal(["Weapons"], vm.GroupFilter.Selected);
        Assert.Equal("Alpha", Assert.Single(vm.DisplayedMods).Name);
    }
}
