using System;
using System.IO;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.SaveManager.Services;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Plugins.SaveManager;

[Integration]
public class SaveManagerSettingsTests : IDisposable
{
    private readonly string _legacy = Path.Combine(Path.GetTempPath(), "CMM_SaveSettings_" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        if (File.Exists(_legacy)) File.Delete(_legacy);
    }

    private SaveManagerSettings Open(IPluginSettings store)
        => new(store, _legacy, Substitute.For<IPluginLogger>());

    [Fact]
    public void TheOldFileIsBroughtOverWhenNothingIsStoredYet()
    {
        File.WriteAllText(_legacy, """{ "Games": { "skyrim": { "SaveFolder": "/saves" } } }""");

        var settings = Open(new MemoryPluginSettings());

        Assert.Equal("/saves", settings.For("skyrim").SaveFolder);
    }

    [Fact]
    public void TheOldFileIsLeftOnDisk()
    {
        File.WriteAllText(_legacy, """{ "Games": { "skyrim": { "SaveFolder": "/saves" } } }""");

        Open(new MemoryPluginSettings());

        Assert.True(File.Exists(_legacy));
    }

    [Fact]
    public void WhatIsStoredWinsOverTheOldFile()
    {
        File.WriteAllText(_legacy, """{ "Games": { "skyrim": { "SaveFolder": "/old" } } }""");
        var store = new MemoryPluginSettings();
        Open(store).Update("skyrim", s => s.SaveFolder = "/new");

        Assert.Equal("/new", Open(store).For("skyrim").SaveFolder);
    }
}
