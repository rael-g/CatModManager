using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

public class SessionViewModelTests
{
    private readonly IModManagerState _state = Substitute.For<IModManagerState>();
    private readonly GameProfile _default  = new(1, "Default",  IsOpen: true);
    private readonly GameProfile _hardcore = new(2, "Hardcore", IsOpen: false);

    private SessionViewModel Session()
    {
        _state.Profiles.Returns([_default, _hardcore]);
        return new SessionViewModel(_state);
    }

    [Fact]
    public void PickingAProfileOpensIt()
    {
        Session().CurrentProfile = _hardcore;

        _state.Received(1).SwitchProfileAsync(2);
    }

    [Fact]
    public void WhatTheSelectorWritesBackByItselfOpensNothing()
    {
        var session = Session();

        session.CurrentProfile = null;
        session.CurrentProfile = _default;

        _state.DidNotReceive().SwitchProfileAsync(Arg.Any<long>());
    }

    [Fact]
    public void ARefusedSwitchPutsTheSelectorBack()
    {
        var answer = new TaskCompletionSource<bool>();
        _state.SwitchProfileAsync(2).Returns(answer.Task);
        var session = Session();
        session.CurrentProfile = _hardcore;
        var raised = new List<string?>();
        session.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        answer.SetResult(false);

        Assert.Contains(nameof(SessionViewModel.CurrentProfile), raised);
        Assert.Equal(_default, session.CurrentProfile);
    }

    [Theory]
    [InlineData(false, "Mount")]
    [InlineData(true,  "Unmount")]
    public async Task TheMountButtonDoesWhatItSays(bool mounted, string text)
    {
        var session = Session();
        _state.IsMounted.Returns(mounted);
        _state.SessionChanged += Raise.Event<Action>();

        Assert.Equal(text, session.MountText);
        await session.ToggleMountCommand.ExecuteAsync(null);

        await _state.Received(mounted ? 0 : 1).MountAsync();
        await _state.Received(mounted ? 1 : 0).UnmountAsync();
    }
}
