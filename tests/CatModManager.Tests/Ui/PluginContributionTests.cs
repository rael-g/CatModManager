using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using Xunit;

namespace CatModManager.Tests.Ui;

/// <summary>
/// Which plugin a registration belongs to. Nothing in the SDK says — the host knows only because it
/// is the one calling <c>Initialize</c>, one plugin at a time.
/// </summary>
public class PluginContributionTests
{
    private static UiExtensionHost Host() => new();

    [Fact]
    public void WhatAPluginRegistersIsCountedUnderIt()
    {
        var host = Host();

        host.AttributingTo = "nexus";
        host.RegisterInspectorTab(new FakeTab());
        host.RegisterInspectorSection(new FakeSection());
        host.AttributingTo = null;

        Assert.Equal(["inspector tab", "inspector section"], host.Contributions["nexus"]);
    }

    [Fact]
    public void TwoPluginsAreNotMixed()
    {
        var host = Host();

        host.AttributingTo = "nexus";
        host.RegisterInspectorTab(new FakeTab());
        host.AttributingTo = "fomod";
        host.RegisterModInstaller(new FakeInstaller());
        host.AttributingTo = null;

        Assert.Equal(["inspector tab"], host.Contributions["nexus"]);
        Assert.Equal(["installer"],     host.Contributions["fomod"]);
    }

    /// <summary>
    /// Registering outside a plugin's own initialization happens: a folder target group is rebuilt
    /// whenever the game changes. It belongs to nobody rather than to whoever loaded last.
    /// </summary>
    [Fact]
    public void ARegistrationWithNobodyInitialisingIsCreditedToNobody()
    {
        var host = Host();

        host.RegisterInspectorTab(new FakeTab());

        Assert.Empty(host.Contributions);
    }

    [Fact]
    public void RegisteringTheSameKindTwiceCountsTwice()
    {
        var host = Host();

        host.AttributingTo = "nexus";
        host.RegisterInspectorTab(new FakeTab());
        host.RegisterInspectorTab(new FakeTab());

        Assert.Equal(2, host.Contributions["nexus"].Count(c => c == "inspector tab"));
    }

    private sealed class FakeTab : IInspectorTab
    {
        public string TabId    => "fake";
        public string TabLabel => "FAKE";
        public int    Order    => 0;
        public bool   IsVisible(IModInfo? selectedMod) => true;
        public object CreateView(IModInfo? mod) => new object();
    }

    private sealed class FakeSection : IInspectorSection
    {
        public string SectionId => "fake.section";
        public string TabId     => "cmm.info";
        public int    Order     => 0;
        public bool   IsVisible(IModInfo? selectedMod) => true;
        public object CreateView(IModInfo? mod) => new object();
    }

    private sealed class FakeInstaller : IModInstaller
    {
        public string Name => "fake";

        public bool CanInstall(string archivePath) => false;
        public System.Threading.Tasks.Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx) =>
            throw new NotSupportedException();
    }
}
