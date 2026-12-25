using System;
using System.Collections.Generic;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

public class InfoTabViewModelTests
{
    private readonly IModManagerState _state = Substitute.For<IModManagerState>();
    private readonly InfoTabViewModel _tab;
    private readonly List<string?>    _changed = new();

    public InfoTabViewModelTests()
    {
        _state.InspectedMod.Returns((IModInfo?)null);
        _tab = new InfoTabViewModel(
            _state, Substitute.For<IModAction>(), Substitute.For<IModAction>(), Substitute.For<IModAction>());
        _tab.PropertyChanged += (_, e) => _changed.Add(e.PropertyName);
    }

    private Mod Inspect(string name)
    {
        var mod = new Mod(name, "/mods/" + name, 0);
        _state.InspectedMod.Returns(mod);
        _state.InspectedModChanged += Raise.Event<Action>();
        return mod;
    }

    [Fact]
    public void ItShowsTheInspectedMod()
    {
        Assert.Null(_tab.Mod);

        var mod = Inspect("SkyUI");

        Assert.Same(mod, _tab.Mod);
    }

    [Fact]
    public void PinningAndMovingTheModAreSeenAsTheyHappen()
    {
        _state.MountPoints.Returns([new MountPoint("data", "Data", "Data"), new MountPoint("root", "Root", "")]);
        var mod = Inspect("SkyUI");
        _changed.Clear();

        mod.IsPinned = true;
        mod.MountPointId = "root";

        Assert.True(_tab.IsPinned);
        Assert.Equal("Root", _tab.MountPointName);
        Assert.Equal([nameof(InfoTabViewModel.IsPinned), nameof(InfoTabViewModel.MountPointName)], _changed);
    }

    [Theory]
    [InlineData(null, "Game folder")]
    [InlineData("data", "Data")]
    [InlineData("DATA", "Data")]
    [InlineData("gone", "gone")]
    public void TheMountPointIsTheOneTheModGoesTo(string? id, string expected)
    {
        _state.MountPoints.Returns([new MountPoint("root", "Game folder", ""), new MountPoint("data", "Data", "Data")]);

        Inspect("SkyUI").MountPointId = id;

        Assert.Equal(expected, _tab.MountPointName);
    }

    [Fact]
    public void WithoutAModThereIsNoMountPoint()
    {
        _state.MountPoints.Returns([new MountPoint("data", "Data", "Data")]);

        Assert.Null(_tab.MountPointName);
    }

    [Fact]
    public void AModNoLongerShownIsNotListenedTo()
    {
        var first = Inspect("SkyUI");
        Inspect("SKSE");
        _changed.Clear();

        first.IsPinned = true;

        Assert.Empty(_changed);
    }
}
