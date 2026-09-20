using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// Renaming and dissolving a group, which act on every mod in it. A group is not a row anywhere —
/// it exists because mods point at it — so both operations are rewrites of the membership.
/// </summary>
public class ModListGroupEditingTests
{
    private static Mod InGroup(string name, string group, params string[] others)
    {
        var mod = new Mod(name, "/mods/" + name, 0, group);
        foreach (var other in others) mod.JoinGroup(other);
        return mod;
    }

    private static ModListViewModel Answering(string? rename, bool confirm = true)
    {
        var vm = new ModListViewModel
        {
            RequestGroupName    = _      => Task.FromResult(rename),
            ConfirmGroupRemoval = (_, _) => Task.FromResult(confirm),
        };
        return vm;
    }

    private static string[] Offered(ModListViewModel vm) =>
        vm.GroupFilter.Choices.Select(c => c.Name).ToArray();

    [Fact]
    public async Task RenamingAGroupCarriesEveryModInIt()
    {
        var vm = Answering("Armour");
        vm.AllMods.Add(InGroup("Alpha", "Armor"));
        vm.AllMods.Add(InGroup("Beta",  "Armor"));

        await vm.RenameGroupCommand.ExecuteAsync("Armor");

        Assert.Equal(["Armour"], Offered(vm));
        Assert.All(vm.AllMods, m => Assert.Equal("Armour", m.Group));
    }

    /// <summary>The whole point: "Textures" and "textures" stop being two groups.</summary>
    [Fact]
    public async Task RenamingOntoAGroupThatExistsMergesTheTwo()
    {
        var vm = Answering("Textures");
        vm.AllMods.Add(InGroup("Alpha", "Textures"));
        vm.AllMods.Add(InGroup("Beta",  "textures"));

        await vm.RenameGroupCommand.ExecuteAsync("textures");

        Assert.Equal(["Textures"], Offered(vm));
        Assert.Equal(2, vm.AllMods.Count(m => m.Group == "Textures"));
    }

    [Fact]
    public async Task RenamingAGroupThatIsNotTheMainOneLeavesTheMainOneAlone()
    {
        var vm = Answering("The Collection");
        var mod = InGroup("Alpha", "Weapons", "My Collection");
        vm.AllMods.Add(mod);

        await vm.RenameGroupCommand.ExecuteAsync("My Collection");

        Assert.Equal("Weapons", mod.Group);
        Assert.Equal(["The Collection", "Weapons"], mod.Groups.Order());
    }

    [Fact]
    public async Task DecliningTheRenameChangesNothing()
    {
        var vm = Answering(null);
        vm.AllMods.Add(InGroup("Alpha", "Armor"));

        await vm.RenameGroupCommand.ExecuteAsync("Armor");

        Assert.Equal(["Armor"], Offered(vm));
    }

    [Fact]
    public async Task DissolvingAGroupTakesEveryModOutOfIt()
    {
        var vm = Answering(null);
        vm.AllMods.Add(InGroup("Alpha", "Weapons", "My Collection"));
        vm.AllMods.Add(InGroup("Beta",  "Armour", "My Collection"));

        await vm.DissolveGroupCommand.ExecuteAsync("My Collection");

        Assert.Equal(["Armour", "Weapons"], Offered(vm));
        Assert.Equal(2, vm.AllMods.Count);
    }

    /// <summary>
    /// A mod whose only group is dissolved is still installed, and points at "no group" rather than
    /// at one that stopped existing.
    /// </summary>
    [Fact]
    public async Task AModLeftWithoutAGroupFallsBackToNoGroup()
    {
        var vm = Answering(null);
        var mod = InGroup("Alpha", "Weapons");
        vm.AllMods.Add(mod);

        await vm.DissolveGroupCommand.ExecuteAsync("Weapons");

        Assert.Equal(Mod.NoGroup, mod.Group);
        Assert.Equal([Mod.NoGroup], mod.Groups);
    }

    [Fact]
    public async Task DecliningTheDissolveChangesNothing()
    {
        var vm = Answering(null, confirm: false);
        vm.AllMods.Add(InGroup("Alpha", "Weapons"));

        await vm.DissolveGroupCommand.ExecuteAsync("Weapons");

        Assert.Equal(["Weapons"], Offered(vm));
    }

    [Fact]
    public async Task TheFilterOffersBothOperationsOnAGroup()
    {
        var vm = Answering("Armour");
        vm.AllMods.Add(InGroup("Alpha", "Armor"));

        vm.GroupFilter.Choices.Single().RenameCommand.Execute(null);
        await Task.Yield();

        Assert.Equal(["Armour"], Offered(vm));
    }
}
