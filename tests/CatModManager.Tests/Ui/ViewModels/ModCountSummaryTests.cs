using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The status bar counts what a mount would deploy, so the number has to follow the checkboxes and
/// not just the folder.
/// </summary>
public class ModCountSummaryTests
{
    private static ModListViewModel Build()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(new Mod("On1",  "/mods/on1",  0) { IsEnabled = true });
        vm.AllMods.Add(new Mod("Off1", "/mods/off1", 0) { IsEnabled = false });
        vm.AllMods.Add(new Mod("On2",  "/mods/on2",  0) { IsEnabled = true });
        vm.RebuildDisplayedMods();
        return vm;
    }

    [Fact]
    public void CountsTheEnabledModsAgainstTheInstalledOnes()
    {
        Assert.Equal("2 / 3 Mods", Build().ModCountSummary);
    }

    [Fact]
    public void DisablingAModLowersTheCountWithoutRemovingIt()
    {
        var vm = Build();

        vm.AllMods.First(m => m.Name == "On1").IsEnabled = false;

        Assert.Equal("1 / 3 Mods", vm.ModCountSummary);
    }

    /// <summary>
    /// With no filter on, enabling a mod leaves the displayed rows byte for byte identical, and the
    /// rebuild takes an early exit. The count still moved, and the status bar has to hear about it.
    /// </summary>
    [Fact]
    public void AnnouncesTheChangeEvenWhenTheVisibleRowsStayTheSame()
    {
        var vm = Build();
        var announced = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => announced.Add(e.PropertyName);

        vm.AllMods.First(m => m.Name == "Off1").IsEnabled = true;

        Assert.Equal(3, vm.DisplayedMods.Count);
        Assert.Contains(nameof(ModListViewModel.ModCountSummary), announced);
        Assert.Equal("3 / 3 Mods", vm.ModCountSummary);
    }
}
