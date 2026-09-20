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
    private static Mod InGroup(string name, string group) =>
        new(name, "/mods/" + name, 0, group);

    [Fact]
    public void FillingTheListOffersTheGroupsItContains()
    {
        var vm = new ModListViewModel();

        vm.AllMods.Add(InGroup("Alpha", "Weapons"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));
        vm.AllMods.Add(InGroup("Gamma", "Weapons"));

        Assert.Equal(["All", "Armour", "Weapons"], vm.Groups);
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

        Assert.Equal(["All", "Armour", "Weapons"], vm.Groups);
    }

    [Fact]
    public void RenamingTheLastModOfAGroupRetiresIt()
    {
        var vm = new ModListViewModel();
        var mod = InGroup("Alpha", "Weapons");
        vm.AllMods.Add(mod);

        mod.Group = "Armour";

        Assert.Equal(["All", "Armour"], vm.Groups);
    }

    [Fact]
    public void LosingTheSelectedGroupFallsBackToAll()
    {
        var vm = new ModListViewModel();
        var mod = InGroup("Alpha", "Weapons");
        vm.AllMods.Add(mod);
        vm.SelectedGroup = "Weapons";

        vm.AllMods.Remove(mod);

        Assert.Equal("All", vm.SelectedGroup);
    }

    [Fact]
    public void FilteringByAGroupShowsOnlyThatGroup()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(InGroup("Alpha", "Weapons"));
        vm.AllMods.Add(InGroup("Beta", "Armour"));

        vm.SelectedGroup = "Weapons";

        Assert.Equal("Alpha", Assert.Single(vm.DisplayedMods).Name);
    }
}
