using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The chip editor, which is the only place a mod can be put in a second group. Picking an existing
/// group is the common case; creating one is what the old free-text field made the only case.
/// </summary>
public class ModGroupsEditorTests
{
    private static ModGroupsEditorViewModel Editing(Mod mod, params string[] known)
    {
        var vm = new ModGroupsEditorViewModel { KnownGroups = () => known };
        vm.Show(mod);
        return vm;
    }

    private static Mod AMod(string group = "Weapons") => new("Sword", "/mods/Sword", 0, group);

    private static string[] Chips(ModGroupsEditorViewModel vm) =>
        vm.Chips.Select(c => c.IsMain ? $"*{c.Name}" : c.Name).ToArray();

    [Fact]
    public void TheMainGroupComesFirstAndIsMarked()
    {
        var mod = AMod();
        mod.JoinGroup("Armour");

        Assert.Equal(["*Weapons", "Armour"], Chips(Editing(mod)));
    }

    [Fact]
    public void JoiningAGroupAddsAChip()
    {
        var vm = Editing(AMod());

        vm.JoinCommand.Execute("My Collection");

        Assert.Equal(["*Weapons", "My Collection"], Chips(vm));
    }

    [Fact]
    public void LeavingAGroupDropsItsChip()
    {
        var mod = AMod();
        mod.JoinGroup("Armour");
        var vm = Editing(mod);

        vm.LeaveCommand.Execute(vm.Chips.Single(c => c.Name == "Armour"));

        Assert.Equal(["*Weapons"], Chips(vm));
    }

    /// <summary>The invariant, seen from the editor: no chip can be left without a main one.</summary>
    [Fact]
    public void LeavingTheMainGroupPromotesAnother()
    {
        var mod = AMod();
        mod.JoinGroup("Armour");
        var vm = Editing(mod);

        vm.LeaveCommand.Execute(vm.Chips.Single(c => c.IsMain));

        Assert.Equal(["*Armour"], Chips(vm));
    }

    [Fact]
    public void LeavingTheOnlyGroupFallsBackToNoGroup()
    {
        var vm = Editing(AMod());

        vm.LeaveCommand.Execute(vm.Chips.Single());

        Assert.Equal([$"*{Mod.NoGroup}"], Chips(vm));
    }

    [Fact]
    public void PromotingAChipMakesItTheMainGroup()
    {
        var mod = AMod();
        mod.JoinGroup("Armour");
        var vm = Editing(mod);

        vm.MakeMainCommand.Execute(vm.Chips.Single(c => c.Name == "Armour"));

        Assert.Equal("Armour", mod.Group);
        Assert.Equal(["*Armour", "Weapons"], Chips(vm));
    }

    /// <summary>
    /// Typing nothing already offers the groups in use: choosing is the every-day operation, and the
    /// user should not have to guess a name to be shown the list.
    /// </summary>
    [Fact]
    public void TheGroupsInUseAreOfferedBeforeAnythingIsTyped()
    {
        var vm = Editing(AMod(), "Weapons", "Armour", "Textures");

        Assert.Equal(["Armour", "Textures"], vm.Suggestions.ToArray());
    }

    [Fact]
    public void TypingNarrowsTheSuggestionsWithoutCaringAboutCase()
    {
        var vm = Editing(AMod(), "Armour", "Textures", "Armour Patches");

        vm.Draft = "armour";

        Assert.Equal(["Armour", "Armour Patches"], vm.Suggestions.ToArray());
    }

    [Fact]
    public void AGroupTheModIsAlreadyInIsNotOffered()
    {
        var mod = AMod();
        mod.JoinGroup("Armour");

        Assert.DoesNotContain("Armour", Editing(mod, "Armour", "Textures").Suggestions);
    }

    /// <summary>
    /// The button says whether the name will be created, which is how "Textures", "textures" and
    /// "Texture" stop being three groups in one installation.
    /// </summary>
    [Fact]
    public void AnUnknownNameReadsAsNewAndAKnownOneDoesNot()
    {
        var vm = Editing(AMod(), "Armour");

        vm.Draft = "armour";
        Assert.False(vm.IsNewGroup);

        vm.Draft = "Armor";
        Assert.True(vm.IsNewGroup);
    }

    [Fact]
    public void ThereIsNothingToJoinUntilSomethingIsTyped()
    {
        var vm = Editing(AMod(), "Armour");

        Assert.False(vm.JoinDraftCommand.CanExecute(null));

        vm.Draft = "Armour";
        Assert.True(vm.JoinDraftCommand.CanExecute(null));
    }

    [Fact]
    public void JoiningWhatWasTypedClearsTheField()
    {
        var vm = Editing(AMod(), "Armour");
        vm.Draft = "Armour";

        vm.JoinDraftCommand.Execute(null);

        Assert.Null(vm.Draft);
        Assert.Equal(["*Weapons", "Armour"], Chips(vm));
    }

    [Fact]
    public void AGroupTheModIsInCannotBeJoinedTwice()
    {
        var vm = Editing(AMod(), "Weapons");

        vm.Draft = "weapons";

        Assert.False(vm.JoinDraftCommand.CanExecute(null));
    }

    /// <summary>Showing another mod stops the editor from answering for the previous one.</summary>
    [Fact]
    public void ShowingAnotherModForgetsTheFirst()
    {
        var first = AMod();
        var vm    = Editing(first);

        vm.Show(new Mod("Bow", "/mods/Bow", 0, "Armour"));
        first.JoinGroup("Textures");

        Assert.Equal(["*Armour"], Chips(vm));
    }

    [Fact]
    public void ShowingNoModLeavesNoChips()
    {
        var vm = Editing(AMod());

        vm.Show(null);

        Assert.Empty(vm.Chips);
    }
}
