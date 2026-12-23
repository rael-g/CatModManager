using System;
using System.Collections.Generic;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

public class ToolsTabViewModelTests
{
    private readonly IModManagerState    _state = Substitute.For<IModManagerState>();
    private readonly List<IExternalTool> _tools = [new ExternalTool { Name = "xEdit" }];
    private readonly ToolsTabViewModel   _tab;

    public ToolsTabViewModelTests()
    {
        _state.Tools.Returns(_ => _tools.ToArray());
        _tab = new ToolsTabViewModel(_state);
    }

    private void Announce() => _state.ToolsChanged += Raise.Event<Action>();

    [Fact]
    public void TheSelectionSurvivesTheListChangingAroundIt()
    {
        var picked = _tools[0];
        _tab.SelectedTool = picked;

        _tools.Insert(0, new ExternalTool { Name = "LOOT" });
        Announce();

        Assert.Equal(_tools, _tab.Tools);
        Assert.Same(picked, _tab.SelectedTool);
    }

    [Fact]
    public void AToolThatIsGoneIsNoLongerSelected()
    {
        _tab.SelectedTool = _tools[0];

        _tools.Clear();
        Announce();

        Assert.Null(_tab.SelectedTool);
    }

    [Fact]
    public void AnAddedToolIsSelected()
    {
        var added = new ExternalTool { Name = "New tool" };
        _state.AddTool().Returns(_ => { _tools.Add(added); return added; });

        _tab.AddTool();

        Assert.Same(added, _tab.SelectedTool);
    }
}
