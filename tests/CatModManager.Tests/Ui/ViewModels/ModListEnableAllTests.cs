using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The master checkbox of the ✓ column acts on what is on screen. The whole point of it is the
/// filtered case: a mod hidden by a group or a search must come out of it untouched.
/// </summary>
public class ModListEnableAllTests
{
    private static Mod Make(string name, string group) =>
        new(name, "/mods/" + name, 0, group) { IsEnabled = false };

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

        vm.AllDisplayedEnabled = true;

        Assert.All(vm.AllMods, m => Assert.True(m.IsEnabled));
    }

    [Fact]
    public void AGroupFilterKeepsTheHiddenModsOutOfIt()
    {
        var vm = Filled();
        vm.GroupFilter.Choices.Single(c => c.Name == "Weapons").IsSelected = true;

        vm.AllDisplayedEnabled = true;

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

        vm.AllDisplayedEnabled = false;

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

        vm.AllDisplayedEnabled = true;

        Assert.Equal(1, saves);
    }

    [Fact]
    public void AskingForWhatIsAlreadyTrueChangesNothing()
    {
        int saves = 0;
        var vm = Filled();
        vm.AutoSave = () => saves++;

        vm.AllDisplayedEnabled = false;

        Assert.Equal(0, saves);
    }

    /// <summary>
    /// The third state is the one that carries information: it says the listed mods disagree, which
    /// a plain checked/unchecked box would have to lie about.
    /// </summary>
    [Fact]
    public void ItReadsBackAsMixedWhileTheListedModsDisagree()
    {
        var vm = Filled();
        Assert.False(vm.AllDisplayedEnabled);

        vm.DisplayedMods[0].IsEnabled = true;
        Assert.Null(vm.AllDisplayedEnabled);

        vm.AllDisplayedEnabled = true;
        Assert.True(vm.AllDisplayedEnabled);
    }

    private sealed class Release(System.Action onDispose) : System.IDisposable
    {
        public void Dispose() => onDispose();
    }
}
