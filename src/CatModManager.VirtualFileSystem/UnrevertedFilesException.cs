using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatModManager.VirtualFileSystem;

/// <summary>A file an unmount could not put back, and what the filesystem said when it tried.</summary>
public sealed record UnrevertedFile(string RelPath, string Reason);

/// <summary>
/// An unmount that put back everything except <see cref="Files"/>. Those stay recorded, so the next
/// unmount tries them again; every other file is already reverted.
/// </summary>
public sealed class UnrevertedFilesException(string mountPoint, int total, IReadOnlyList<UnrevertedFile> files)
    : IOException($"{files.Count} of {total} file(s) in '{mountPoint}' could not be put back; " +
                  $"first: '{files[0].RelPath}' ({files[0].Reason})")
{
    public string MountPoint { get; } = mountPoint;
    public int Total { get; } = total;
    public IReadOnlyList<UnrevertedFile> Files { get; } = files;
}
