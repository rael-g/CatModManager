using CatModManager.Core.Models;
using CatModManager.Core.Services;
using Xunit;

namespace CatModManager.Tests.Core.Models;

/// <summary>
/// The mod CMM makes for itself: how it is named, and what the name has to be able to say later.
/// </summary>
public class OverwriteFolderTests
{
    [Fact]
    public void TheNameSaysWhichProfileAndWhichMountPoint()
    {
        Assert.Equal("[overwrite] Default — data", OverwriteFolder.NameFor("Default", "data"));
    }

    [Fact]
    public void OnlyWhatCmmMadeIsRecognisedAsMade()
    {
        Assert.True(OverwriteFolder.IsOverwrite("[overwrite] Default — data"));
        Assert.False(OverwriteFolder.IsOverwrite("SkyUI"));
        Assert.False(OverwriteFolder.IsOverwrite(null));
    }

    /// <summary>
    /// The mount point comes back out of the name because that is what puts a captured file back on
    /// the path it was taken from. Without it the folder deploys somewhere else, or nowhere.
    /// </summary>
    [Fact]
    public void TheMountPointComesBackOutOfTheName()
    {
        Assert.Equal("data", OverwriteFolder.MountPointIdOf("[overwrite] Default — data"));
        Assert.Null(OverwriteFolder.MountPointIdOf("SkyUI"));
    }

    /// <summary>
    /// A profile is named by the user, and nothing stops them from using the separator or a slash.
    /// Both would make the name unreadable, or the folder unwritable.
    /// </summary>
    [Fact]
    public void AProfileNamedAfterTheSeparatorDoesNotConfuseIt()
    {
        var name = OverwriteFolder.NameFor("Before — After", "data");

        Assert.Equal("data", OverwriteFolder.MountPointIdOf(name));
    }

    [Fact]
    public void AProfileNamedWithASlashStillMakesAFolder()
    {
        Assert.DoesNotContain('/', OverwriteFolder.NameFor("Skyrim/Legacy", "data"));
    }

    /// <summary>
    /// Every other newly found mod arrives switched off, because nobody asked for it to be deployed.
    /// This one holds files the user asked to keep in the game folder, and a captured file that does
    /// not come back is a file they lost.
    /// </summary>
    [Fact]
    public void TheOverwriteArrivesOnAndKnowingWhereItDeploys()
    {
        var found = new Mod("[overwrite] Default — data", "/mods/[overwrite] Default — data", 0);
        var other = new Mod("SkyUI", "/mods/SkyUI", 0);

        ModFolderReconciler.Reconcile([], [found, other]);

        Assert.True(found.IsEnabled);
        Assert.Equal("data", found.MountPointId);

        Assert.False(other.IsEnabled);
        Assert.Null(other.MountPointId);
    }
}
