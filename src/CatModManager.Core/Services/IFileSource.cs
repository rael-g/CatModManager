using System;
using System.IO;

namespace CatModManager.Core.Services;

public interface IFileSource
{
    long Length { get; }
    DateTime LastWriteTime { get; }
    Stream OpenRead();
}

/// <summary>
/// A file on disk, described without being opened: the constructor reads only size and modification
/// time, and the bytes are reached through <see cref="OpenRead"/>.
/// </summary>
public class PhysicalFileSource : IFileSource
{
    public string FilePath { get; }
    public long Length { get; }
    public DateTime LastWriteTime { get; }

    public PhysicalFileSource(string filePath) : this(filePath, new FileInfo(filePath)) { }

    /// <param name="info">
    /// Size and modification time already read. A directory walk hands these over for free; asking
    /// for them again is a second <c>stat</c> of a file the caller just looked at.
    /// </param>
    public PhysicalFileSource(string filePath, FileInfo info)
    {
        // Use the long path prefix to bypass Windows 260-character limit
        if (OperatingSystem.IsWindows())
            FilePath = filePath.StartsWith(@"\\?\") ? filePath : @"\\?\" + Path.GetFullPath(filePath);
        else
            FilePath = Path.GetFullPath(filePath);

        Length = info.Length;
        LastWriteTime = info.LastWriteTime;
    }

    /// <summary>
    /// Opens the file for reading.
    ///
    /// <see cref="FileShare.Delete"/> is not optional: these files sit under the mount point, which
    /// is exactly the set the hard link driver renames aside and deletes, and Windows refuses both
    /// while a handle is open without it.
    /// </summary>
    public Stream OpenRead() =>
        new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
