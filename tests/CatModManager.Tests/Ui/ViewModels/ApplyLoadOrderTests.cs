using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// An order handed in from outside — a sorter, a plugin reading the game's own rules — against a
/// list the user has already arranged. What it may move, and what it must leave alone.
/// </summary>
public class ApplyLoadOrderTests
{
    private static ModListViewModel WithMods(params string[] names)
    {
        var vm = new ModListViewModel();
        foreach (var n in names) vm.AllMods.Add(new Mod(n, $"/mods/{n}", 0));
        vm.UpdatePriorities();
        vm.RebuildDisplayedMods();
        return vm;
    }

    private static Mod Mod(ModListViewModel vm, string name) => vm.AllMods.First(m => m.Name == name);

    private static string[] Order(ModListViewModel vm) => vm.AllMods.Select(m => m.Name).ToArray();

    [Fact]
    public void TheGivenOrderIsTheOrder()
    {
        var vm = WithMods("A", "B", "C");

        vm.ApplyLoadOrder([Mod(vm, "C"), Mod(vm, "A"), Mod(vm, "B")]);

        Assert.Equal(["C", "A", "B"], Order(vm));
    }

    /// <summary>
    /// Priority is read off the position, so a reorder that left it stale would hand the conflict to
    /// the mod that used to win.
    /// </summary>
    [Fact]
    public void PriorityFollowsTheNewPositions()
    {
        var vm = WithMods("A", "B", "C");

        vm.ApplyLoadOrder([Mod(vm, "C"), Mod(vm, "A"), Mod(vm, "B")]);

        Assert.Equal(2, Mod(vm, "C").Priority);
        Assert.Equal(0, Mod(vm, "B").Priority);
    }

    /// <summary>
    /// Sorting one kind of file sorts that kind. A mod the sorter never heard of keeps the place the
    /// user put it in, rather than being swept to an end of the list it never asked for.
    /// </summary>
    [Fact]
    public void AModNotNamedKeepsItsExactPosition()
    {
        var vm = WithMods("A", "B", "C", "D");

        vm.ApplyLoadOrder([Mod(vm, "D"), Mod(vm, "A")]);

        Assert.Equal(["D", "B", "C", "A"], Order(vm));
    }

    [Fact]
    public void AModNamedTwiceIsPlacedOnce()
    {
        var vm = WithMods("A", "B", "C");

        vm.ApplyLoadOrder([Mod(vm, "C"), Mod(vm, "C"), Mod(vm, "A")]);

        Assert.Equal(["C", "B", "A"], Order(vm));
    }

    /// <summary>
    /// A caller holding a list from before an uninstall must not be able to reorder the rest by
    /// mentioning something that is gone.
    /// </summary>
    [Fact]
    public void AModThatIsNotInTheListIsIgnored()
    {
        var vm      = WithMods("A", "B");
        var removed = new Mod("Gone", "/mods/Gone", 0);

        vm.ApplyLoadOrder([removed, Mod(vm, "B"), Mod(vm, "A")]);

        Assert.Equal(["B", "A"], Order(vm));
    }

    [Fact]
    public void NamingNothingChangesNothing()
    {
        var vm = WithMods("A", "B", "C");

        vm.ApplyLoadOrder([]);

        Assert.Equal(["A", "B", "C"], Order(vm));
    }

    /// <summary>
    /// The band is the user's standing instruction about what stays on top. An order computed
    /// somewhere that does not know about it cannot dissolve it by accident.
    /// </summary>
    [Fact]
    public void ThePinnedBandSurvivesAnOrderThatIgnoresIt()
    {
        var vm = WithMods("A", "B", "C");
        vm.SetPinned(Mod(vm, "C"), true);

        vm.ApplyLoadOrder([Mod(vm, "A"), Mod(vm, "B"), Mod(vm, "C")]);

        Assert.True(vm.AllMods[0].IsPinned);
        Assert.Equal("C", vm.AllMods[0].Name);
    }
}
