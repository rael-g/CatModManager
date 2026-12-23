using System.Collections.Generic;
using System.IO;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.PluginSdk;

public class KnownExecutablesTests
{
    private static readonly KnownExecutables<string> Known = new(new Dictionary<string, string>
    {
        ["SkyrimSE"] = "skyrim",
        ["re2"]      = "re2r",
    });

    private static readonly string GameFolder = Path.Combine("games", "Skyrim");

    [Fact]
    public void TheConfiguredExecutableIsRecognisedByName()
        => Assert.Equal("skyrim", Known.Find(Path.Combine("x", "skyrimse.exe"), null, _ => false));

    [Fact]
    public void AWrapperScriptIsRecognisedByItsStem()
        => Assert.Equal("re2r", Known.Find(Path.Combine("x", "re2.sh"), null, _ => false));

    [Fact]
    public void ALauncherIsSeenThroughByTheGameFolder()
    {
        string exe = Path.Combine(GameFolder, "SkyrimSE.exe");
        Assert.Equal("skyrim", Known.Find("steam", GameFolder, p => p == exe));
    }

    [Fact]
    public void TheExecutablesOwnFolderIsSearchedLast()
    {
        string exe = Path.Combine(GameFolder, "SkyrimSE.exe");
        Assert.Equal("skyrim", Known.Find(Path.Combine(GameFolder, "launcher.exe"), null, p => p == exe));
    }

    [Fact]
    public void NothingKnownIsNull()
        => Assert.Null(Known.Find(Path.Combine(GameFolder, "launcher.exe"), GameFolder, _ => false));
}
