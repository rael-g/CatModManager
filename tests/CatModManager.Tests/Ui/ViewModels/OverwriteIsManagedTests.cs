using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The overwrite is a mod in every mechanism and none of the liberties. It holds what the other mods
/// deposited, so it wins over all of them or the files it kept are buried by the mod they came from.
/// </summary>
public class OverwriteIsManagedTests
{
    private static Mod Overwrite() =>
        new(OverwriteFolder.NameFor("Default", "data"), "/mods/overwrite", 0);

    private ModListViewModel ListOf(params Mod[] mods)
    {
        var list = new ModListViewModel();
        foreach (var mod in mods) list.AllMods.Add(mod);
        list.RebuildDisplayedMods();
        return list;
    }

    /// <summary>
    /// The Files tab shows what was kept. What was discarded left no file to show, so the tab has to
    /// lead to the rules — otherwise an empty list reads as "nothing is being deleted".
    /// </summary>
    [Fact]
    public void TheFilesTabPointsAtTheRulesOnlyForTheOverwrite()
    {
        var inspector = new ModInspectorViewModel(new Support.MockLogService());

        inspector.OnModChanged(Overwrite());
        Assert.True(inspector.IsOverwriteSelected);

        inspector.OnModChanged(new Mod("SkyUI", "/mods/SkyUI", 0));
        Assert.False(inspector.IsOverwriteSelected);
    }

    /// <summary>
    /// Two mods found at once are listed alphabetically, and the bracket in the name would put the
    /// overwrite second. Which one leads is not a matter of spelling.
    /// </summary>
    [Fact]
    public void ItLeadsTheModsFoundAlongsideIt()
    {
        var overwrite = Overwrite();

        var result = ModFolderReconciler.Reconcile(
            [], [new Mod("Apocalypse", "/mods/Apocalypse", 0), overwrite]);

        Assert.Equal(overwrite, result.Mods.First());
    }
}
