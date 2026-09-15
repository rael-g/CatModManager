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
    /// A game's mount points are a set, not a path: switching game does not move them, it replaces
    /// them with different ones. A group is how a contributor says that, and the entries the last
    /// game brought must not survive into the next one.
    /// </summary>
    [Fact]
    public void ReplacingAGroupTakesTheOldEntriesWithIt()
    {
        var host = new UiExtensionHost();
        host.RegisterFolderTarget(new FolderTarget("Mods", () => "/mods", 30));

        host.SetFolderTargetGroup("mount-points",
            [new FolderTarget("Data", () => "/skyrim/Data", 80),
             new FolderTarget("SKSE", () => "/skyrim/SKSE", 80)]);

        Assert.Equal(["Mods", "Data", "SKSE"], host.FolderTargets.Select(t => t.Label));

        host.SetFolderTargetGroup("mount-points", [new FolderTarget("Mods2", () => "/fo4/Mods2", 80)]);

        Assert.Equal(["Mods", "Mods2"], host.FolderTargets.Select(t => t.Label));
    }

    /// <summary>A game with no mount points leaves nothing of the last one behind.</summary>
    [Fact]
    public void AnEmptyGroupIsAnAnswerAndNotANoOp()
    {
        var host = new UiExtensionHost();
        host.SetFolderTargetGroup("mount-points", [new FolderTarget("Data", () => "/data", 80)]);
        host.SetFolderTargetGroup("mount-points", []);

        Assert.Empty(host.FolderTargets);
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
