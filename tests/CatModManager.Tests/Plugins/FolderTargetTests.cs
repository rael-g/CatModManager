using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using Xunit;

namespace CatModManager.Tests.Plugins;

/// <summary>
/// The list of folders worth opening is contributed, not written into the window. Which means the
/// shell's own folders and a plugin's arrive by the same door, and a plugin cannot be pushed to the
/// end just for loading late.
/// </summary>
public class FolderTargetTests
{
    [Fact]
    public void APluginLandsWhereItAskedTo_NotWhereItLoaded()
    {
        var host = new UiExtensionHost();

        host.RegisterFolderTarget(new FolderTarget("Saves",     () => "/saves", 55));
        host.RegisterFolderTarget(new FolderTarget("Mods",      () => "/mods",  30));
        host.RegisterFolderTarget(new FolderTarget("Downloads", () => "/dl",    50));
        host.RegisterFolderTarget(new FolderTarget("App data",  () => "/data",  60));

        Assert.Equal(["Mods", "Downloads", "Saves", "App data"],
                     host.FolderTargets.Select(t => t.Label));
    }

    /// <summary>
    /// Switching game changes where "Mods" points without the registration changing, which is why
    /// the path is a delegate and not a string captured at startup.
    /// </summary>
    [Fact]
    public void ThePathIsReadAgainEveryTime()
    {
        string? modsFolder = "/games/skyrim/mods";
        var target = new FolderTarget("Mods", () => modsFolder, 30);

        Assert.Equal("/games/skyrim/mods", target.Path);

        modsFolder = "/games/fallout/mods";
        Assert.Equal("/games/fallout/mods", target.Path);

        modsFolder = null;
        Assert.Null(target.Path);
    }
}
