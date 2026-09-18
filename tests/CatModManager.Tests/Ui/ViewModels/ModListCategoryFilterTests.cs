using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The category filter is derived from the mods in the list, not accumulated as they arrive — a
/// list filled without going through the code that happened to remember to refresh it still has to
/// offer the categories it contains.
/// </summary>
public class ModListCategoryFilterTests
{
    private static Mod WithCategory(string name, string category) =>
        new(name, $"/mods/{name}", 0, false, category);

    [Fact]
    public void FillingTheListOffersTheCategoriesItContains()
    {
        var vm = new ModListViewModel();

        vm.AllMods.Add(WithCategory("Alpha", "Weapons"));
        vm.AllMods.Add(WithCategory("Beta", "Armour"));
        vm.AllMods.Add(WithCategory("Gamma", "Weapons"));

        Assert.Equal(["All", "Armour", "Weapons"], vm.Categories);
    }

    [Fact]
    public void ALoadThatSuppressesUpdatesStillEndsWithTheCategories()
    {
        var vm = new ModListViewModel();

        using (vm.SuppressUpdates())
        {
            vm.AllMods.Add(WithCategory("Alpha", "Weapons"));
            vm.AllMods.Add(WithCategory("Beta", "Armour"));
        }

        Assert.Equal(["All", "Armour", "Weapons"], vm.Categories);
    }

    [Fact]
    public void RenamingTheLastModOfACategoryRetiresIt()
    {
        var vm = new ModListViewModel();
        var mod = WithCategory("Alpha", "Weapons");
        vm.AllMods.Add(mod);

        mod.Category = "Armour";

        Assert.Equal(["All", "Armour"], vm.Categories);
    }

    [Fact]
    public void LosingTheSelectedCategoryFallsBackToAll()
    {
        var vm = new ModListViewModel();
        var mod = WithCategory("Alpha", "Weapons");
        vm.AllMods.Add(mod);
        vm.SelectedCategory = "Weapons";

        vm.AllMods.Remove(mod);

        Assert.Equal("All", vm.SelectedCategory);
    }

    [Fact]
    public void FilteringByACategoryShowsOnlyThatCategory()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(WithCategory("Alpha", "Weapons"));
        vm.AllMods.Add(WithCategory("Beta", "Armour"));

        vm.SelectedCategory = "Weapons";

        Assert.Equal("Alpha", Assert.Single(vm.DisplayedMods).Name);
    }
}
