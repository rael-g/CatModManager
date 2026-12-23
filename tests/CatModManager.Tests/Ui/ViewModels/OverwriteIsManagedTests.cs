using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The capture folder is a mod in every mechanism. What it does not get is the liberties: it holds
/// what the other mods deposited and the user chose to keep, so it arrives on and above them, and
/// deleting the row would throw those files away.
/// </summary>
public class OverwriteIsManagedTests
{
    private const string Path = "/mods/[overwrite] Default — data";

    private static Mod Folder() => new("[overwrite] Default — data", Path, 0);

    private static IReadOnlyDictionary<string, string> Registry() =>
        new Dictionary<string, string> { [ModFolderReconciler.PathKey(Path)] = "data" };

    /// <summary>
    /// The name is the user's to change, so nothing may be read out of it. What ties the folder to
    /// its mount point is the record written when the capture happened.
    /// </summary>
    [Fact]
    public void ItsMountPointComesFromTheRegistryAndNotFromItsName()
    {
        var renamed = new Mod("My kept files", Path, 0);

        var result = ModFolderReconciler.Reconcile([], [renamed], Registry(), [Path]);

        Assert.True(result.Mods.Single().IsOverwrite);
        Assert.Equal("data", result.Mods.Single().MountPointId);
    }

    [Fact]
    public void AFolderNamedLikeOneButNotRecordedIsAnOrdinaryMod()
    {
        var result = ModFolderReconciler.Reconcile([], [Folder()]);

        var mod = result.Mods.Single();
        Assert.False(mod.IsOverwrite);
        Assert.Null(mod.MountPointId);
        Assert.False(mod.IsEnabled);
    }

    /// <summary>
    /// Deployed under the mods it captured from, a kept file would be buried by the mod it was kept
    /// from. The band is what holds it above them, and the user can still take it out of the band.
    /// </summary>
    [Fact]
    public void ItArrivesEnabledAndPinned()
    {
        var result = ModFolderReconciler.Reconcile(
            [], [new Mod("Apocalypse", "/mods/Apocalypse", 0), Folder()], Registry(), [Path]);

        var mod = result.Mods.Single(m => m.IsOverwrite);
        Assert.True(mod.IsEnabled);
        Assert.True(mod.IsPinned);
        Assert.False(result.Mods.Single(m => !m.IsOverwrite).IsPinned);
    }

    /// <summary>
    /// The mods library is shared by every profile, so a scan finds every profile's capture folder.
    /// Taking them all in is what put "[overwrite] Skyrim copy — root" into the list of a profile
    /// that will never mount it, ticked, saying it is about to deploy.
    /// </summary>
    [Fact]
    public void AnotherProfilesCaptureFolderIsNotTakenIn()
    {
        var result = ModFolderReconciler.Reconcile([], [Folder()], Registry());

        Assert.Empty(result.Mods);
        Assert.Empty(result.Added);
    }

    /// <summary>
    /// Only what arrives is refused. One already in the profile stays through every refresh: dropping
    /// it would throw away the user's order, and the files are his.
    /// </summary>
    [Fact]
    public void OneAlreadyInTheProfileSurvivesAnOrdinaryRefresh()
    {
        var mine = Folder();

        var result = ModFolderReconciler.Reconcile([mine], [Folder()], Registry());

        Assert.Same(mine, result.Mods.Single());
        Assert.Empty(result.Removed);
    }

    /// <summary>
    /// IsOverwrite is not written to the profile, so a reloaded list comes back not knowing. The
    /// registry is applied over the whole list rather than only over what the scan just found.
    /// </summary>
    [Fact]
    public void AReloadedListLearnsAgainWhichFolderIsWhich()
    {
        var reloaded = new Mod("[overwrite] Default — data", Path, 0);

        ModFolderReconciler.Reconcile([reloaded], [new Mod("x", Path, 0)], Registry());

        Assert.True(reloaded.IsOverwrite);
    }

    /// <summary>
    /// The Files tab shows what was kept. What was ignored left no file to show, so the tab has to
    /// lead to the rules — otherwise an empty list reads as "no rule is being applied".
    /// </summary>
    [Fact]
    public void TheFilesTabPointsAtTheRulesOnlyForTheOverwrite()
    {
        var state = Substitute.For<IModManagerState>();
        var tab   = new FilesTabViewModel(
            state, () => System.Threading.Tasks.Task.CompletedTask, Substitute.For<IPluginLogger>());

        state.InspectedMod.Returns(new Mod("anything", Path, 0) { IsOverwrite = true });
        state.InspectedModChanged += Raise.Event<System.Action>();
        Assert.True(tab.IsCapture);

        state.InspectedMod.Returns(new Mod("SkyUI", "/mods/SkyUI", 0));
        state.InspectedModChanged += Raise.Event<System.Action>();
        Assert.False(tab.IsCapture);
    }
}
