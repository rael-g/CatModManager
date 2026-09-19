using System;
using System.Collections.Generic;
using System.IO;

namespace CatModManager.VirtualFileSystem;

/// <summary>
/// Metadata of a node, file or directory alike.
/// </summary>
public record FileSystemNodeInfo
{
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public DateTime CreationTime { get; init; } = DateTime.Now;
    public DateTime LastAccessTime { get; init; } = DateTime.Now;
    public DateTime LastWriteTime { get; init; } = DateTime.Now;
}

/// <summary>
/// A read-only view of a filesystem, whatever backs it.
/// Paths are relative to the root of that view and use forward slashes.
/// </summary>
public interface IFileSystem
{
    /// <summary>Metadata of <paramref name="path"/>, or null if nothing lives there.</summary>
    FileSystemNodeInfo? GetInfo(string path);

    /// <summary>Names of the immediate children of a directory, empty if the path is not one.</summary>
    IEnumerable<string> ReadDirectory(string path);

    /// <summary>Opens a file for reading, or returns null if the path is absent or a directory.</summary>
    Stream? OpenFile(string path);

    /// <summary>
    /// Returns the absolute physical path of the file on disk, or null if the file
    /// is backed by an archive or another non-physical source.
    /// Used by HardlinkDriver to create NTFS hard links without copying bytes.
    /// </summary>
    string? GetPhysicalPath(string path);
}

/// <summary>
/// Publishes an <see cref="IFileSystem"/> at a real directory, and takes it back down.
/// Disposing an instance that is still mounted unmounts it.
/// </summary>
public interface IFileSystemDriver : IDisposable
{
    /// <summary>
    /// Makes <paramref name="fileSystem"/> visible at <paramref name="mountPoint"/>.
    /// A no-op if this driver already holds a mount.
    /// </summary>
    void Mount(string mountPoint, IFileSystem fileSystem);

    /// <summary>
    /// Restores the mount point to what it held before <see cref="Mount"/>. Safe to call without a
    /// live mount: an implementation may use it to clean up what an earlier session left behind.
    /// </summary>
    void Unmount();

    /// <summary>Whether a mount is currently published.</summary>
    bool IsMounted { get; }

    /// <summary>
    /// Absolute paths this driver put in the mount point and has since taken back out, backups
    /// included. Read after <see cref="Unmount"/>, by whoever works out what in the folder is
    /// <em>not</em> ours.
    ///
    /// Mount points nest — a game root contains its Data folder — so no single driver's answer is
    /// the whole answer, and a driver surveying on its own way out calls the still-deployed links of
    /// its neighbour foreign.
    /// </summary>
    IReadOnlyCollection<string> RevertedPaths => [];

    /// <summary>Files of the game that something outside CMM replaced while this mount was up.</summary>
    int RewrittenGameFiles => 0;

    /// <summary>
    /// Paths, relative to the mount point, written to through the file this driver deployed rather
    /// than over it — so the mod's own copy is no longer what it shipped. A driver that cannot tell
    /// the difference answers empty.
    /// </summary>
    IReadOnlyList<string> EditedInPlace => [];

    /// <summary>The mount point this driver last reverted, or null if it never held one.</summary>
    string? RevertedMountPoint => null;
}



