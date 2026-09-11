using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// Some mods have to win over everything, and dragging them back to the top after every install is
/// work the machine should remember. Pinning reserves a band at the high end of the load order:
/// pinned mods sit above every unpinned one and are still ordered against each other.
/// </summary>
public class PinnedPriorityBandTests
{
    private static Mod Pinned(string name) => new(name, $"/mods/{name}", 0) { IsPinned = true };
    private static Mod Loose(string name)  => new(name, $"/mods/{name}", 0);

    private static ModListViewModel ListOf(params Mod[] mods)
    {
        var list = new ModListViewModel();
        foreach (var mod in mods) list.AllMods.Add(mod);
        list.UpdatePriorities();
        list.RebuildDisplayedMods();
        return list;
    }

    private static string[] Names(ModListViewModel list) => list.AllMods.Select(m => m.Name).ToArray();

    [Fact]
    public void DraggingAPinnedModPastTheBandLeavesItAtTheBottomOfTheBand()
    {
        var list = ListOf(Pinned("A"), Pinned("B"), Pinned("C"), Loose("D"), Loose("E"));

        list.BeginDragReorder(list.AllMods[0]);
        list.DragOver(list.AllMods[4]);
        list.EndDragReorder();

        Assert.Equal(["B", "C", "A", "D", "E"], Names(list));
    }

    [Fact]
    public void AnUnpinnedModCannotClimbIntoTheBand()
    {
        var list = ListOf(Pinned("A"), Loose("B"), Loose("C"));

        list.BeginDragReorder(list.AllMods[2]);
        list.DragOver(list.AllMods[0]);
        list.EndDragReorder();

        Assert.Equal(["A", "C", "B"], Names(list));
    }

    [Fact]
    public void PinnedModsStillReorderAgainstEachOther()
    {
        var list = ListOf(Pinned("A"), Pinned("B"), Loose("C"));

        list.MoveMod(1, 0);

        Assert.Equal(["B", "A", "C"], Names(list));
    }

    /// <summary>
    /// Joining the band goes under the mods pinned before it: pinning is a promotion over the loose
    /// mods, not over the ones the user already ranked.
    /// </summary>
    [Fact]
    public void PinningAModMovesItToTheBottomOfTheBand()
    {
        var list = ListOf(Pinned("A"), Loose("B"), Loose("C"));

        list.SetPinned(list.AllMods[2], true);

        Assert.Equal(["A", "C", "B"], Names(list));
        Assert.Equal(2, list.PinnedCount);
    }

    [Fact]
    public void UnpinningAModLeavesItAtTheTopOfTheLooseMods()
    {
        var list = ListOf(Pinned("A"), Pinned("B"), Loose("C"));

        list.SetPinned(list.AllMods[0], false);

        Assert.Equal(["B", "A", "C"], Names(list));
        Assert.Equal(1, list.PinnedCount);
    }

    /// <summary>
    /// The band is an order, so it is also a priority: a pinned mod outranks every unpinned one no
    /// matter what the numbers were before.
    /// </summary>
    [Fact]
    public void TheBandIsWorthMorePriorityThanTheRest()
    {
        var list = ListOf(Pinned("A"), Loose("B"), Loose("C"));

        Assert.True(list.AllMods.Single(m => m.Name == "A").Priority >
                    list.AllMods.Single(m => m.Name == "B").Priority);
    }

    /// <summary>
    /// A profile written before pinning existed, or a scan that prepended what it found, hands over
    /// a list with the band broken. It is put back without disturbing the order inside each part.
    /// </summary>
    [Fact]
    public void ALoadedListIsPutBackIntoTheBand()
    {
        var list = ListOf(Loose("B"), Pinned("A"), Loose("C"), Pinned("Z"));

        list.EnforcePinnedBand();

        Assert.Equal(["A", "Z", "B", "C"], Names(list));
    }

    /// <summary>
    /// Installing puts the new mod at the top, which is where the user is looking for it — but the
    /// top of the unpinned part, not of the list.
    /// </summary>
    [Fact]
    public void AFreshlyInstalledModLandsUnderTheBand()
    {
        var list = ListOf(Pinned("overwrite"), Pinned("A"), Loose("B"), Loose("C"));

        list.InsertNewMod(Loose("New"));

        Assert.Equal(["overwrite", "A", "New", "B", "C"], Names(list));
    }

    /// <summary>
    /// The defect this pair exists for: installing placed the mod above the band and nothing put it
    /// back, so the row moved on its own the next time the app opened. Whatever installing produces
    /// has to survive a reload untouched.
    /// </summary>
    [Fact]
    public void InstallingLeavesTheOrderAReloadWouldAlsoProduce()
    {
        var list = ListOf(Pinned("overwrite"), Loose("B"), Loose("C"));

        list.InsertNewMod(Loose("New"));
        var afterInstall = Names(list);

        list.EnforcePinnedBand();

        Assert.Equal(afterInstall, Names(list));
    }

    /// <summary>A mod installed already pinned belongs at the top of the band, not under it.</summary>
    [Fact]
    public void AFreshlyInstalledPinnedModLandsAtTheTop()
    {
        var list = ListOf(Pinned("A"), Loose("B"));

        list.InsertNewMod(Pinned("New"));

        Assert.Equal(["New", "A", "B"], Names(list));
    }

    [Fact]
    public void AListWithNoPinnedModsIsOrderedFreely()
    {
        var list = ListOf(Loose("A"), Loose("B"), Loose("C"));

        list.BeginDragReorder(list.AllMods[2]);
        list.DragOver(list.AllMods[0]);
        list.EndDragReorder();

        Assert.Equal(["C", "A", "B"], Names(list));
    }
}
