using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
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

    [Fact]
    public void AFolderIsOpenedForOneModAtATime()
    {
        var mod = new Mod("Alpha", "/mods/alpha", 0);

        Assert.True(new OpenModFolderAction().IsEnabled([mod]));
        Assert.False(new OpenModFolderAction().IsEnabled([mod, mod]));
    }
}
