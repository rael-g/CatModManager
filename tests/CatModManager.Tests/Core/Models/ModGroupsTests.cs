using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;
using Xunit;

namespace CatModManager.Tests.Core.Models;

/// <summary>
/// A mod belongs to several groups, one of which is the main one. The pair has to stay consistent:
/// there is no state in which the mod points at a group it is not in.
/// </summary>
public class ModGroupsTests
{
    [Fact]
    public void AFreshModIsInItsMainGroupAndNothingElse()
    {
        var mod = new Mod();

        Assert.Equal(Mod.NoGroup, mod.Group);
        Assert.Equal([Mod.NoGroup], mod.Groups);
    }

    [Fact]
    public void TheMainGroupIsOneOfTheGroups()
    {
        var mod = new Mod { Group = "Gameplay" };

        Assert.Contains("Gameplay", mod.Groups);
    }

    [Fact]
    public void PromotingAGroupKeepsTheOneItReplaced()
    {
        var mod = new Mod { Group = "Gameplay" };

        mod.Group = "Armor";

        Assert.Equal("Armor", mod.Group);
        Assert.Equal(["Gameplay", "Armor"], mod.Groups);
    }

    [Fact]
    public void ChangingTheMainGroupLeavesTheExtrasAlone()
    {
        var mod = new Mod { Group = "Gameplay" };
        mod.JoinGroup("My Collection");

        mod.Group = "Armor";

        Assert.Equal(["Armor", "Gameplay", "My Collection"], mod.Groups.Order());
    }

    [Fact]
    public void AGroupPromotedToMainIsNotListedTwice()
    {
        var mod = new Mod { Group = "Gameplay" };
        mod.JoinGroup("Armor");

        mod.Group = "Armor";

        Assert.Equal(["Gameplay", "Armor"], mod.Groups);
    }

    [Fact]
    public void ABlankGroupIsNoGroup()
    {
        var mod = new Mod { Group = "Gameplay" };

        mod.Group = "   ";

        Assert.Equal(Mod.NoGroup, mod.Group);
    }

    [Fact]
    public void TheSameGroupTypedInAnotherCaseIsTheSameGroup()
    {
        var mod = new Mod { Group = "Gameplay" };

        mod.JoinGroup("gameplay");

        Assert.Single(mod.Groups);
    }

    [Fact]
    public void LeavingTheMainGroupPromotesAnotherOne()
    {
        var mod = new Mod { Group = "Gameplay" };
        mod.JoinGroup("Armor");

        mod.LeaveGroup("Gameplay");

        Assert.Equal("Armor", mod.Group);
        Assert.Equal(["Armor"], mod.Groups);
    }

    [Fact]
    public void LeavingTheOnlyGroupLeavesTheModWithoutOne()
    {
        var mod = new Mod { Group = "Gameplay" };

        mod.LeaveGroup("Gameplay");

        Assert.Equal(Mod.NoGroup, mod.Group);
        Assert.Equal([Mod.NoGroup], mod.Groups);
    }

    [Fact]
    public void LeavingAnExtraGroupDoesNotTouchTheMainOne()
    {
        var mod = new Mod { Group = "Gameplay" };
        mod.JoinGroup("Armor");

        mod.LeaveGroup("Armor");

        Assert.Equal("Gameplay", mod.Group);
        Assert.Equal(["Gameplay"], mod.Groups);
    }

    [Fact]
    public void LeavingAGroupTheModIsNotInChangesNothing()
    {
        var mod = new Mod { Group = "Gameplay" };

        mod.LeaveGroup("Armor");

        Assert.Equal("Gameplay", mod.Group);
        Assert.Equal(["Gameplay"], mod.Groups);
    }

    /// <summary>
    /// The list column reads the whole membership, so joining a group has to reach whoever is bound
    /// to it — the main group alone announcing itself leaves the row showing the previous set.
    /// </summary>
    [Fact]
    public void JoiningAGroupAnnouncesTheNewMembership()
    {
        var mod  = new Mod { Group = "Gameplay" };
        var seen = new List<string>();
        mod.PropertyChanged += (_, e) => seen.Add(e.PropertyName!);

        mod.JoinGroup("Armor");

        Assert.Contains(nameof(Mod.Groups), seen);
        Assert.Equal(["Gameplay", "Armor"], mod.Groups);
    }

    [Fact]
    public void TheMainGroupIsAnnouncedOnlyOnceTheMembershipIsSettled()
    {
        var mod = new Mod { Group = "Gameplay" };
        IReadOnlyList<string>? whenAnnounced = null;
        mod.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Mod.Group)) whenAnnounced = mod.Groups;
        };

        mod.Group = "Armor";

        Assert.Equal(["Gameplay", "Armor"], whenAnnounced);
    }

    [Fact]
    public void ReadingBackAMainGroupThatIsAlsoAnExtraListsItOnce()
    {
        var mod = new Mod();

        mod.SetGroups("Gameplay", ["Armor", "gameplay"]);

        Assert.Equal("Gameplay", mod.Group);
        Assert.Equal(["Armor", "Gameplay"], mod.Groups.Order());
    }

    [Fact]
    public void ReadingBackReplacesWhateverTheModHadBefore()
    {
        var mod = new Mod { Group = "Gameplay" };
        mod.JoinGroup("Armor");

        mod.SetGroups("Quests", []);

        Assert.Equal(["Quests"], mod.Groups);
    }
}
