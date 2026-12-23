using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.Plugins;

public class BuiltinGroupActionsTests
{
    private readonly IModManagerState _state = Substitute.For<IModManagerState>();
    private string? _typed;

    public BuiltinGroupActionsTests() =>
        _state.When(s => s.ChangeTogether(Arg.Any<Action>())).Do(call => call.Arg<Action>()());

    private static Mod InGroup(string name, string group, params string[] others)
    {
        var mod = new Mod(name, "/mods/" + name, 0, group);
        foreach (var other in others) mod.JoinGroup(other);
        return mod;
    }

    private IReadOnlyList<IModAction> Offered(string menu, params Mod[] mods)
    {
        _state.AllMods.Returns(mods);
        var actions = new BuiltinGroupActions(_state, () => Task.FromResult(_typed)).All;
        return actions.OfType<IModActionMenu>().Single(m => m.Label == menu).Items(mods).OfType<IModAction>().ToList();
    }

    private Task Choose(string menu, string item, params Mod[] mods) =>
        Offered(menu, mods).Single(a => a.Label == item).ExecuteAsync(mods);

    [Fact]
    public async Task ChoosingAMainGroupReachesEveryModAndKeepsTheirGroups()
    {
        var alpha = InGroup("Alpha", "Weapons");
        var beta  = InGroup("Beta",  "Armour", "My Collection");

        await Choose("Main group", "Weapons", alpha, beta);

        Assert.Equal("Weapons", beta.Group);
        Assert.Equal(["Armour", "My Collection", "Weapons"], beta.Groups.Order());
    }

    [Fact]
    public async Task JoiningAGroupLeavesEachMainGroupAlone()
    {
        var alpha = InGroup("Alpha", "Weapons", "My Collection");
        var beta  = InGroup("Beta",  "Armour");

        await Choose("Add to group", "My Collection", alpha, beta);

        Assert.Equal("Armour", beta.Group);
        Assert.Contains("My Collection", beta.Groups);
    }

    [Fact]
    public async Task LeavingAGroupTakesEveryModOutOfIt()
    {
        var alpha = InGroup("Alpha", "Weapons", "My Collection");
        var beta  = InGroup("Beta",  "Armour",  "My Collection");

        await Choose("Remove from group", "My Collection", alpha, beta);

        Assert.All([alpha, beta], m => Assert.DoesNotContain("My Collection", m.Groups));
    }

    [Fact]
    public void OnlyGroupsThatWouldChangeSomethingAreOffered()
    {
        var alpha = InGroup("Alpha", "Weapons");

        Assert.Equal(["New group..."], Offered("Add to group", alpha).Select(a => a.Label));
        Assert.Equal(["Weapons"], Offered("Remove from group", alpha).Select(a => a.Label));
    }

    [Theory]
    [InlineData("Main group",   "Quests")]
    [InlineData("Add to group", "Weapons")]
    public async Task ANewGroupIsCreatedByWhateverTheMenuDoes(string menu, string mainAfter)
    {
        var alpha = InGroup("Alpha", "Weapons");
        _typed = "Quests";

        await Choose(menu, "New group...", alpha);

        Assert.Contains("Quests", alpha.Groups);
        Assert.Equal(mainAfter, alpha.Group);
    }

    [Fact]
    public async Task DecliningTheNewGroupChangesNothing()
    {
        var alpha = InGroup("Alpha", "Weapons");
        _typed = null;

        await Choose("Main group", "New group...", alpha);

        Assert.Equal(["Weapons"], alpha.Groups);
    }
}
