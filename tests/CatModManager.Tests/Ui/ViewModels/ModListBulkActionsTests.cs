using System;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// What the context menu does to a selection. The chip editor speaks for the mod in the inspector
/// and only for that one, so "these five are weapons" has no other answer.
/// </summary>
public class ModListBulkActionsTests
{
    private static Mod InGroup(string name, string group, params string[] others)
    {
        var mod = new Mod(name, "/mods/" + name, 0, group);
        foreach (var other in others) mod.JoinGroup(other);
        return mod;
    }

    private static ModListViewModel Selecting(params Mod[] mods)
    {
        var vm = new ModListViewModel();
        foreach (var mod in mods) vm.AllMods.Add(mod);
        vm.SelectedMods = mods.ToList();
        return vm;
    }

    /// <summary>
    /// With nothing multi-selected the menu still has to act on the row that was right-clicked, or
    /// every item is dead until the user learns to ctrl-click first.
    /// </summary>
    [Fact]
    public void WithNoSelectionTheActionsFallBackToTheAnchor()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Armour");
        var vm    = new ModListViewModel();
        vm.AllMods.Add(alpha);
        vm.AllMods.Add(beta);
        vm.SelectedMod = beta;

        Assert.Equal([beta], vm.ActionTargets);
    }

    [Fact]
    public void WithNothingSelectedThereIsNothingToActOn()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var vm    = new ModListViewModel();
        vm.AllMods.Add(alpha);
        vm.SelectedMod = null;

        Assert.Empty(vm.ActionTargets);
    }

    /// <summary>
    /// The list's own selection wins over the anchor: the anchor is one of the selected mods, so
    /// acting on it alone would silently skip the other four.
    /// </summary>
    [Fact]
    public void TheSelectionWinsOverTheAnchor()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Armour");
        var vm    = Selecting(alpha, beta);
        vm.SelectedMod = beta;

        Assert.Equal(["Alpha", "Beta"], vm.ActionTargets.Select(m => m.Name).Order());
    }

    /// <summary>
    /// The filter is rebuilt from the mods, so a bulk change has to leave it consistent — the menu
    /// reads its group list from there.
    /// </summary>
    [Fact]
    public void ABulkChangeLeavesTheOfferedGroupsConsistent()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Weapons");
        var vm    = Selecting(alpha, beta);

        vm.Batch(() => alpha.Group = beta.Group = "Quests");

        Assert.Equal(["Quests", "Weapons"], vm.GroupFilter.Choices.Select(c => c.Name));
    }
    /// <summary>
    /// The row checkbox is the fastest way to turn a mod off, and with five rows highlighted it has
    /// to mean the five. Otherwise the selection is decoration on that one gesture.
    /// </summary>
    [Fact]
    public void TickingOneSelectedRowTicksThemAll()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Armour");
        var vm    = Selecting(alpha, beta);

        vm.SetEnabledFromRow(alpha, false);

        Assert.False(beta.IsEnabled);
    }

    [Fact]
    public void ABatchSavesOnceHoweverManyModsItChanges()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Armour");
        var vm    = Selecting(alpha, beta);
        var saves = 0;
        vm.AutoSave = () => saves++;

        vm.Batch(() => alpha.IsEnabled = beta.IsEnabled = false);

        Assert.Equal(1, saves);
    }

    [Fact]
    public void ABatchThatChangesNothingSavesNothing()
    {
        var vm    = Selecting(InGroup("Alpha", "Weapons"));
        var saves = 0;
        vm.AutoSave = () => saves++;

        vm.Batch(() => 0);

        Assert.Equal(0, saves);
    }

    [Fact]
    public void ABatchThatThrowsLeavesTheListSavingAgain()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var vm    = Selecting(alpha);
        var saves = 0;
        vm.AutoSave = () => saves++;

        Assert.Throws<InvalidOperationException>(() => vm.Batch<int>(() => throw new InvalidOperationException()));
        alpha.IsEnabled = false;

        Assert.Equal(1, saves);
    }

    [Fact]
    public void ChangingASelectedModFromCodeLeavesTheOthersAlone()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Armour");
        Selecting(alpha, beta);

        alpha.IsEnabled = false;

        Assert.True(beta.IsEnabled);
    }

    [Fact]
    public void ARowOutsideTheSelectionSpeaksOnlyForItself()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Armour");
        var gamma = InGroup("Gamma", "Quests");
        var vm    = Selecting(alpha, beta);
        vm.AllMods.Add(gamma);

        vm.SetEnabledFromRow(gamma, false);

        Assert.True(alpha.IsEnabled);
        Assert.True(beta.IsEnabled);
    }

    [Fact]
    public void TheSummaryCountsWhatIsSelectedAndHowMuchOfItIsOn()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Armour");
        var vm    = Selecting(alpha, beta);

        Assert.True(vm.HasManySelected);
        Assert.Equal("2 mods selected", vm.SelectionSummary);

        vm.SetEnabledFromRow(alpha, false);
        Assert.Equal("0 enabled \u00b7 2 disabled", vm.SelectionEnabledSummary);
    }

    /// <summary>One mod is a mod, not a count: the inspector keeps speaking for it.</summary>
    [Fact]
    public void OneSelectedModIsNotASelection()
    {
        var vm = Selecting(InGroup("Alpha", "Weapons"));

        Assert.False(vm.HasManySelected);
    }
}
