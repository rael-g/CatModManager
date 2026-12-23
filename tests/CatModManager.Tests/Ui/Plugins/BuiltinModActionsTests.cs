using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.Plugins;

public class BuiltinModActionsTests
{
    [Fact]
    public async Task DisableReachesEveryModItIsHanded()
    {
        var alpha = new Mod("Alpha", "/mods/alpha", 1);
        var beta  = new Mod("Beta",  "/mods/beta",  0);

        await new SetModsEnabledAction("Disable", enabled: false).ExecuteAsync([alpha, beta]);

        Assert.False(alpha.IsEnabled);
        Assert.False(beta.IsEnabled);
    }

    [Fact]
    public void NothingSelectedGreysTheActionOut()
    {
        IModAction action = new SetModsEnabledAction("Enable", enabled: true);

        Assert.False(action.IsEnabled([]));
    }

    private static IModManagerState With(params MountPoint[] points)
    {
        var state = Substitute.For<IModManagerState>();
        state.MountPoints.Returns(points);
        state.When(s => s.ChangeTogether(Arg.Any<Action>())).Do(call => call.Arg<Action>()());
        return state;
    }

    private static readonly MountPoint Data = new("data", "Data", "Data");
    private static readonly MountPoint Root = new("root", "Root", "");

    [Fact]
    public async Task ChangingTheMountPointReachesEveryMod()
    {
        var alpha  = new Mod("Alpha", "/mods/alpha", 1);
        var beta   = new Mod("Beta",  "/mods/beta",  0);
        var action = new ChangeMountPointAction(With(Data, Root), (_, _) => Task.FromResult<string?>("root"));

        await action.ExecuteAsync([alpha, beta]);

        Assert.Equal("root", alpha.MountPointId);
        Assert.Equal("root", beta.MountPointId);
    }

    [Theory]
    [InlineData(null,   null,   "data")]
    [InlineData("root", "root", "root")]
    [InlineData("root", null,   null)]
    public async Task ThePickerHighlightsWhatTheModsAgreeOn(string? first, string? second, string? highlighted)
    {
        string? shown = "unasked";
        var action = new ChangeMountPointAction(With(Data, Root), (_, current) =>
        {
            shown = current;
            return Task.FromResult<string?>(null);
        });

        await action.ExecuteAsync([new Mod { MountPointId = first }, new Mod { MountPointId = second }]);

        Assert.Equal(highlighted, shown);
    }

    [Fact]
    public void ASingleMountPointLeavesNothingToChange()
    {
        var action = new ChangeMountPointAction(With(Data), (_, _) => Task.FromResult<string?>(null));

        Assert.False(action.IsEnabled([new Mod()]));
    }

    [Theory]
    [InlineData(true,  "Removed Alpha.")]
    [InlineData(false, null)]
    public async Task RemovingOnlySaysSoWhenItHappened(bool removed, string? message)
    {
        var state = With();
        state.RemoveModsAsync(Arg.Any<IReadOnlyList<IModInfo>>()).Returns(removed);

        Assert.Equal(message, await new RemoveModsAction(state).ExecuteAsync([new Mod("Alpha", "/mods/alpha", 0)]));
    }

    [Fact]
    public void AFolderIsOpenedForOneModAtATime()
    {
        var mod = new Mod("Alpha", "/mods/alpha", 0);

        Assert.True(new OpenModFolderAction().IsEnabled([mod]));
        Assert.False(new OpenModFolderAction().IsEnabled([mod, mod]));
    }
}
