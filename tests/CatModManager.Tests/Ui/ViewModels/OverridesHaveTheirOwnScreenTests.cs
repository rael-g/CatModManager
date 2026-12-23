using System;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// A capture folder deploys like a mod and is kept in the list that gets mounted, but it is not one
/// of the user's mods: he never installed it, and deleting it throws away files that exist nowhere
/// else. So it is shown apart from them.
/// </summary>
public class OverridesHaveTheirOwnScreenTests
{
    private static ModListViewModel WithBoth()
    {
        var list = new ModListViewModel();
        list.AllMods.Add(new Mod("SkyUI", "/mods/SkyUI", 1) { IsEnabled = true });
        list.AllMods.Add(new Mod("[overwrite] Default — data", "/mods/ovr", 0)
        {
            IsEnabled = true, IsOverwrite = true, MountPointId = "data"
        });
        return list;
    }

    private readonly IModManagerState _state = Substitute.For<IModManagerState>();

    private OverridesViewModel Screen(ModListViewModel list)
    {
        _state.AllMods.Returns(_ => list.AllMods.ToList());
        list.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ModListViewModel.DisplayedMods)) _state.ModsChanged += Raise.Event<Action>();
        };
        return new OverridesViewModel(_state);
    }

    [Fact]
    public void TheModListDoesNotShowThem()
    {
        Assert.Equal(["SkyUI"], WithBoth().DisplayedMods.Select(m => m.Name));
    }

    /// <summary>Mounting reads AllMods, so hiding the row must not take it out of the list.</summary>
    [Fact]
    public void ItIsStillThereToBeMounted()
    {
        Assert.Contains(WithBoth().AllMods, m => m.IsOverwrite);
    }

    /// <summary>"1 / 2 Mods" for one mod and one capture folder was counting a thing to install.</summary>
    [Fact]
    public void TheCountIsOfModsAndNotOfThem()
    {
        Assert.Equal("1 / 1 Mods", WithBoth().ModCountSummary);
    }

    [Fact]
    public void TheOverridesScreenShowsThem()
    {
        Assert.Equal(["[overwrite] Default — data"], Screen(WithBoth()).Folders.Select(m => m.Name));
    }

    /// <summary>
    /// Which row is a capture folder is not known when the row arrives: the profile is loaded first
    /// and the registry is read over it afterwards, so the flag is written onto a mod already in the
    /// list. That is not a change to the collection, and a screen watching the collection for one
    /// stayed empty while the same rows vanished from the mod list.
    /// </summary>
    [Fact]
    public void LearningLaterThatARowIsOneStillShowsIt()
    {
        var list = new ModListViewModel();
        var mod  = new Mod("kept files", "/mods/ovr", 0);
        list.AllMods.Add(mod);

        var screen = Screen(list);
        Assert.Empty(screen.Folders);

        mod.IsOverwrite = true;
        list.RebuildDisplayedMods();

        Assert.Equal([mod], screen.Folders);
        Assert.Empty(list.DisplayedMods);
        Assert.False(screen.IsEmpty);
    }

    /// <summary>
    /// Being off the mod list leaves the folder unreachable by the one panel that reads what is
    /// inside a mod. Picking it here is the only way in, so it has to be a way in.
    /// </summary>
    [Fact]
    public void PickingOneShowsItInTheInspector()
    {
        var screen = Screen(WithBoth());

        screen.Selected = screen.Folders[0];

        _state.Received().InspectedMod = screen.Folders[0];
        Assert.Equal(screen.Folders[0], screen.Selected);
    }

    [Fact]
    public void TheSelectionGoesWhenTheInspectorMovesOnToAMod()
    {
        var list   = WithBoth();
        var screen = Screen(list);
        screen.Selected = screen.Folders[0];

        _state.InspectedMod = list.AllMods[0];

        Assert.Null(screen.Selected);
    }

    /// <summary>Clearing the selection is not a request to show nothing — it is the other screen taking over.</summary>
    [Fact]
    public void LettingGoOfOneAsksForNothing()
    {
        var screen = Screen(WithBoth());
        screen.Selected = screen.Folders[0];
        _state.ClearReceivedCalls();

        screen.Selected = null;

        _state.DidNotReceive().InspectedMod = Arg.Any<IModInfo?>();
    }
}
