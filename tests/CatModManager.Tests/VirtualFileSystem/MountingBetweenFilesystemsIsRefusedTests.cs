using System;
using System.IO;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.VirtualFileSystem;

/// <summary>
/// Whether a mount point is accepted, which is decided by making a hard link rather than by reading
/// where the paths appear to sit. A bind mount, a btrfs subvolume and a symlinked home all look like
/// one filesystem and are not — and the reverse, two paths that look separate on one filesystem, is
/// just as common.
/// </summary>
[Integration]
public class MountingBetweenFilesystemsIsRefusedTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Link_" + Guid.NewGuid().ToString("N"));

    public MountingBetweenFilesystemsIsRefusedTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string Folder(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void TwoFoldersOnTheSameFilesystemAccept()
    {
        Assert.True(Hardlinks.CanLinkBetween(Folder("mods"), Folder("game")));
    }

    /// <summary>
    /// The probe leaves nothing behind. It writes into the game's own folder, so a file it forgot
    /// would be a file the user finds in their game install and cannot explain.
    /// </summary>
    [Fact]
    public void TheProbeLeavesNothingBehind()
    {
        var mods = Folder("mods");
        var game = Folder("game");

        Hardlinks.CanLinkBetween(mods, game);

        Assert.Empty(Directory.GetFiles(mods));
        Assert.Empty(Directory.GetFiles(game));
    }

    /// <summary>
    /// A destination that does not exist yet is the normal case for a mount point typed by hand, and
    /// the filesystem question is answered by the nearest folder that does exist.
    /// </summary>
    [Fact]
    public void ADestinationNotCreatedYetIsAnsweredByItsParent()
    {
        Assert.True(Hardlinks.CanLinkBetween(
            Folder("mods"), Path.Combine(Folder("game"), "Data", "meshes")));
    }

    /// <summary>
    /// Refusing blocks the user, so it takes a measured no. A question that could not be asked at
    /// all — a path that is nowhere, an empty field — is not one.
    /// </summary>
    [Fact]
    public void AQuestionThatCouldNotBeAskedIsNotARefusal()
    {
        Assert.True(Hardlinks.CanLinkBetween(null, Folder("game")));
        Assert.True(Hardlinks.CanLinkBetween(Folder("mods"), ""));
    }

    /// <summary>
    /// The answer the whole thing exists for, measured against two real filesystems rather than
    /// simulated: the temp folder and the home folder are not the same mount on this machine, and a
    /// mod folder on one deploying into a game on the other is what gets refused.
    /// </summary>
    [Fact]
    public void FoldersOnDifferentFilesystemsRefuse()
    {
        var elsewhere = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".cmm-link-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(elsewhere);

        try
        {
            if (Hardlinks.CanLinkBetween(_root, elsewhere))
                Assert.Skip($"'{_root}' and '{elsewhere}' are on one filesystem here.");

            Assert.False(Hardlinks.CanLinkBetween(_root, elsewhere));
        }
        finally
        {
            try { Directory.Delete(elsewhere, true); } catch { }
        }
    }
}
