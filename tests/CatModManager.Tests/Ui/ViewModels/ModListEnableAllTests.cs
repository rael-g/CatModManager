using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// Enable/disable all acts on what is on screen. The whole point of the command is the filtered
/// case: a mod hidden by a category or a search must come out of it untouched.
/// </summary>
public class ModListEnableAllTests
{
    private static Mod Make(string name, string category) =>
        new(name, $"/mods/{name}", 0, false, category) { IsEnabled = false };

    private static ModListViewModel Filled()
    {
        var vm = new ModListViewModel();
        vm.AllMods.Add(Make("Sword", "Weapons"));
        vm.AllMods.Add(Make("Bow", "Weapons"));
        vm.AllMods.Add(Make("Helmet", "Armour"));
        return vm;
    }

    [Fact]
    public void WithNoFilterItReachesEveryMod()
    {
        var vm = Filled();

        vm.EnableAllDisplayedCommand.Execute(null);

        Assert.All(vm.AllMods, m => Assert.True(m.IsEnabled));
    }

    [Fact]
    public void ACategoryFilterKeepsTheHiddenModsOutOfIt()
    {
        var vm = Filled();
        vm.SelectedCategory = "Weapons";

        vm.EnableAllDisplayedCommand.Execute(null);

        Assert.True(vm.AllMods.Single(m => m.Name == "Sword").IsEnabled);
        Assert.True(vm.AllMods.Single(m => m.Name == "Bow").IsEnabled);
        Assert.False(vm.AllMods.Single(m => m.Name == "Helmet").IsEnabled);
    }

    [Fact]
    public void ASearchKeepsTheHiddenModsOutOfIt()
    {
        var vm = Filled();
        foreach (var mod in vm.AllMods) mod.IsEnabled = true;
        vm.SearchText = "sw";

        vm.DisableAllDisplayedCommand.Execute(null);

        Assert.False(vm.AllMods.Single(m => m.Name == "Sword").IsEnabled);
        Assert.True(vm.AllMods.Single(m => m.Name == "Helmet").IsEnabled);
    }

    [Fact]
    public void TheListSavesOnceForTheWholeBatch()
    {
        int saves = 0;
        int held  = 0;
        var vm = Filled();
        vm.AutoSave = () => { if (held == 0) saves++; };
        vm.SuppressAutoSave = () => { held++; return new Release(() => held--); };

        vm.EnableAllDisplayedCommand.Execute(null);

        Assert.Equal(1, saves);
    }

    [Fact]
    public void AskingForWhatIsAlreadyTrueChangesNothing()
    {
        int saves = 0;
        var vm = Filled();
        vm.AutoSave = () => saves++;

        vm.DisableAllDisplayedCommand.Execute(null);

        Assert.Equal(0, saves);
    }

    private sealed class Release(System.Action onDispose) : System.IDisposable
    {
        public void Dispose() => onDispose();
    }
}
