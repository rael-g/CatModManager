using System.IO;
using CatModManager.Core.Models;
using Xunit;

namespace CatModManager.Tests.Core.Models;

/// <summary>
/// The name a capture folder is created under. It says which profile and mount point the folder was
/// made for so two of them are told apart at a glance — and nothing reads it back: which mount point
/// a folder belongs to is recorded, not spelled.
/// </summary>
public class OverwriteFolderTests
{
    [Fact]
    public void TheNameSaysWhichProfileAndMountPointItWasMadeFor()
    {
        Assert.Equal("[overwrite] Default — data", OverwriteFolder.NameFor("Default", "data"));
    }

    [Fact]
    public void TwoMountPointsGetTwoFolders()
    {
        Assert.NotEqual(OverwriteFolder.NameFor("Default", "data"),
                        OverwriteFolder.NameFor("Default", "root"));
    }

    [Fact]
    public void TwoProfilesGetTwoFolders()
    {
        Assert.NotEqual(OverwriteFolder.NameFor("Default", "data"),
                        OverwriteFolder.NameFor("Modded", "data"));
    }

    /// <summary>
    /// A profile is named by the user, and nothing stops them from using a separator in it.
    /// </summary>
    [Fact]
    public void AProfileNameIsNotAllowedToEscapeTheModsFolder()
    {
        var path = OverwriteFolder.PathFor("/mods", "Skyrim/Legacy", "data");

        Assert.Equal("/mods", Path.GetDirectoryName(path));
    }
}
