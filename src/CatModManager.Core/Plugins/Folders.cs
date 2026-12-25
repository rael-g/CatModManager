using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatModManager.Core.Plugins;

/// <summary>Folder operations that never go through a symbolic link.</summary>
internal static class Folders
{
    public static void Delete(string folder)
    {
        var info = new DirectoryInfo(folder);
        if (info.LinkTarget != null) info.Delete();
        else if (info.Exists) info.Delete(recursive: true);
    }

    /// <summary>Deletes what is in the folder, which may itself be a link, and keeps the folder.</summary>
    public static void Empty(string folder)
    {
        var info = new DirectoryInfo(folder);
        if (!info.Exists) return;

        foreach (var entry in info.GetFileSystemInfos())
        {
            if (entry is DirectoryInfo { LinkTarget: null } child) child.Delete(recursive: true);
            else entry.Delete();
        }
    }

    /// <summary>Copies what is in the folder. A link inside is copied as a link.</summary>
    public static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var entry in new DirectoryInfo(from).GetFileSystemInfos())
        {
            var destination = Path.Combine(to, entry.Name);
            if (entry.LinkTarget is { } target)
            {
                if (entry is DirectoryInfo) Directory.CreateSymbolicLink(destination, target);
                else File.CreateSymbolicLink(destination, target);
            }
            else if (entry is DirectoryInfo) Copy(entry.FullName, destination);
            else File.Copy(entry.FullName, destination, overwrite: true);
        }
    }

    /// <summary>Whether both folders hold the same names with the same content, links by their target.</summary>
    public static bool Same(string one, string other)
    {
        var there = new DirectoryInfo(other).GetFileSystemInfos().ToDictionary(e => e.Name, StringComparer.Ordinal);
        var here = new DirectoryInfo(one).GetFileSystemInfos();
        return here.Length == there.Count && here.All(entry =>
            there.TryGetValue(entry.Name, out var match)
            && match.GetType() == entry.GetType()
            && match.LinkTarget == entry.LinkTarget
            && (entry.LinkTarget != null
                || (entry is FileInfo file
                    ? SameContent(file, (FileInfo)match)
                    : Same(entry.FullName, match.FullName))));
    }

    private static bool SameContent(FileInfo one, FileInfo other) =>
        one.Length == other.Length
        && File.ReadAllBytes(one.FullName).AsSpan().SequenceEqual(File.ReadAllBytes(other.FullName));

    /// <summary>The size of the files in the folder, not counting what links lead to.</summary>
    public static long Size(string folder) =>
        !Directory.Exists(folder)
            ? 0
            : new DirectoryInfo(folder).GetFileSystemInfos().Where(e => e.LinkTarget == null)
                .Sum(e => e is FileInfo file ? file.Length : Size(e.FullName));
}
