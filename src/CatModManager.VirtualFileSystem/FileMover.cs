using System;
using System.IO;

namespace CatModManager.VirtualFileSystem;

/// <summary>
/// Moves a file or folder, on one filesystem or across two, so that the destination is either whole
/// or as it was before. Across two, the copy is made under a <see cref="PartialCopy"/> name.
/// </summary>
public sealed class FileMover(IMoveSteps? steps = null)
{
    private readonly IMoveSteps _steps = steps ?? new DiskMoveSteps();

    /// <param name="overwrite">Whether a file already at the destination is replaced.</param>
    /// <returns>
    /// False when the destination is whole and the source could not be deleted, all or part of it.
    /// </returns>
    /// <exception cref="IOException">When nothing was moved. So may any other I/O failure.</exception>
    public bool Move(string source, string destination, bool overwrite = false)
    {
        if (!overwrite && (File.Exists(destination) || Directory.Exists(destination)))
            throw new IOException($"'{destination}' already exists.");

        if (_steps.TryRename(source, destination)) return true;

        CopyWhole(source, destination, overwrite);

        try { _steps.Delete(source); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        return true;
    }

    private void CopyWhole(string source, string destination, bool overwrite)
    {
        var partial = PartialCopy.Beside(destination);
        try
        {
            Copy(source, partial);

            if (Directory.Exists(partial)) Directory.Move(partial, destination);
            else File.Move(partial, destination, overwrite);
        }
        catch
        {
            Discard(partial);
            throw;
        }
    }

    private void Copy(string source, string destination)
    {
        if (!Directory.Exists(source))
        {
            _steps.Copy(source, destination);
            return;
        }

        Directory.CreateDirectory(destination);
        foreach (var entry in Directory.GetFileSystemEntries(source))
            Copy(entry, Path.Combine(destination, Path.GetFileName(entry)));
    }

    /// <summary>A failure here leaves a leftover, and must not replace the failure that led here.</summary>
    private static void Discard(string partial)
    {
        try
        {
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            else File.Delete(partial);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
