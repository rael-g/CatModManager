using System;
using System.Linq;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.Views;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

public class BuiltinUiTests
{
    [Fact]
    public void CmmsScreensAreRegisteredInTheOrderTheyAreShown()
    {
        var host = new UiExtensionHost();

        BuiltinUi.Register(host, Substitute.For<IModManagerState>(), Substitute.For<IDownloads>(),
            Substitute.For<IRecipeExport>(),
            () => throw new InvalidOperationException(),
            Substitute.For<IPluginLogger>());

        Assert.Equal(["cmm.mods", "cmm.overrides", "cmm.downloads"], host.WorkspaceTabs.Select(t => t.TabId));
        Assert.Equal(["cmm.info", "cmm.files", "cmm.tools", "cmm.log"], host.InspectorTabs.Select(t => t.TabId));
    }

    [Fact]
    public void APluginsTabComesAfterCmms()
    {
        var host = new UiExtensionHost();
        var plugin = Substitute.For<IWorkspaceTab>();
        plugin.TabId.Returns("plugin.tab");

        BuiltinUi.Register(host, Substitute.For<IModManagerState>(), Substitute.For<IDownloads>(),
            Substitute.For<IRecipeExport>(),
            () => throw new InvalidOperationException(),
            Substitute.For<IPluginLogger>());
        host.RegisterWorkspaceTab(plugin);

        Assert.Equal("plugin.tab", host.WorkspaceTabs.Last().TabId);
    }
}
