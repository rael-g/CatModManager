using System.Collections.Generic;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.Plugins;

public class PluginSettingsFileTests
{
    private const string Path = "/data/plugins/p/settings.json";

    private sealed class Prefs
    {
        public bool   Enabled { get; set; }
        public string Name    { get; set; } = "default";
    }

    private sealed class MemoryFiles : StubFileService
    {
        public readonly Dictionary<string, string> Files = new();
        public override bool   FileExists(string path) => Files.ContainsKey(path);
        public override string ReadAllText(string path) => Files[path];
        public override void   WriteAllText(string path, string contents) => Files[path] = contents;
    }

    private static PluginSettingsFile Open(MemoryFiles files)
        => new(Path, files, Substitute.For<IPluginLogger>());

    [Fact]
    public void AKeyNeverSetReadsAsDefaults()
    {
        var prefs = Open(new MemoryFiles()).Get<Prefs>("prefs");

        Assert.Equal("default", prefs.Name);
    }

    [Fact]
    public void ReadingDoesNotWrite()
    {
        var files = new MemoryFiles();

        Open(files).Get<Prefs>("prefs");

        Assert.Empty(files.Files);
    }

    [Fact]
    public void WhatIsSetComesBackAfterReopening()
    {
        var files = new MemoryFiles();
        Open(files).Set("prefs", new Prefs { Enabled = true, Name = "mine" });

        var prefs = Open(files).Get<Prefs>("prefs");

        Assert.True(prefs.Enabled);
        Assert.Equal("mine", prefs.Name);
    }

    [Fact]
    public void SettingOneKeyKeepsTheOthers()
    {
        var files = new MemoryFiles();
        Open(files).Set("a", new Prefs { Name = "first" });
        Open(files).Set("b", new Prefs { Name = "second" });

        Assert.Equal("first", Open(files).Get<Prefs>("a").Name);
    }

    [Fact]
    public void AFileThatIsNotJsonReadsAsDefaults()
    {
        var files = new MemoryFiles();
        files.Files[Path] = "not json {";

        Assert.Equal("default", Open(files).Get<Prefs>("prefs").Name);
    }

    [Fact]
    public void AValueOfTheWrongShapeReadsAsDefaults()
    {
        var files = new MemoryFiles();
        files.Files[Path] = """{ "prefs": [1, 2, 3] }""";

        Assert.Equal("default", Open(files).Get<Prefs>("prefs").Name);
    }
}
