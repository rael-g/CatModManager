using System;
using System.IO;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Tests.Support;

/// <summary>A move between two filesystems, where the copy or the deletion can be made to fail.</summary>
public sealed class CrossDeviceSteps : IMoveSteps
{
    private readonly DiskMoveSteps _disk = new();

    /// <summary>The name of the file whose copy stops half way, as on a full disk.</summary>
    public string? FillsUpAt { get; init; }

    public bool SourceCannotBeDeleted { get; init; }

    public bool TryRename(string source, string destination) => false;

    public void Copy(string source, string destination)
    {
        if (Path.GetFileName(source) != FillsUpAt)
        {
            _disk.Copy(source, destination);
            return;
        }

        var content = File.ReadAllBytes(source);
        File.WriteAllBytes(destination, content[..(content.Length / 2)]);
        throw new IOException("No space left on device");
    }

    public void Delete(string path)
    {
        if (SourceCannotBeDeleted) throw new UnauthorizedAccessException("Permission denied");
        _disk.Delete(path);
    }
}
