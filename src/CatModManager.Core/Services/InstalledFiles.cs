using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>What the install data of a mod says its installs left in its folder.</summary>
public sealed class InstalledFiles
{
    /// <summary>Links are not followed, and neither they nor what they lead to is ever deleted.</summary>
    public static readonly EnumerationOptions EveryFileButLinks = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private readonly string _modFolder;
    private readonly Dictionary<string, InstalledFile> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, InstalledFile> _ignoringCase = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="packages">The data of each package of the mod, in order.</param>
    public InstalledFiles(string modFolder, IReadOnlyList<InstallData> packages)
    {
        _modFolder = modFolder;
        AllRecorded = packages.Count > 0 && packages.All(data => data.Files != null)
                      && new DirectoryInfo(modFolder).LinkTarget == null;

        foreach (var file in packages.SelectMany(data => data.Files ?? []))
            _files[file.Path] = _ignoringCase[file.Path] = file;
    }

    /// <summary>
    /// Whether what is not recorded here is the user's for certain. When false, nothing of the mod
    /// may be deleted.
    /// </summary>
    public bool AllRecorded { get; }

    /// <summary>One for each name, as the last install that brought it left it.</summary>
    public IReadOnlyCollection<InstalledFile> Recorded => _ignoringCase.Values;

    public string Relative(string path) =>
        Path.GetRelativePath(_modFolder, path).Replace(Path.DirectorySeparatorChar, '\\');

    /// <summary>Null when no install put a file of this name there.</summary>
    public InstalledFile? Find(string path)
    {
        var relative = Relative(path);
        return _files.GetValueOrDefault(relative) ?? _ignoringCase.GetValueOrDefault(relative);
    }

    public static bool IsAsLeft(FileInfo file, InstalledFile left) =>
        file.Length == left.Size && file.LastWriteTimeUtc.Ticks == left.Modified;

    /// <summary>Whether the file may be deleted: an install left it and nothing touched it since.</summary>
    public bool CanDelete(string path)
    {
        var file = new FileInfo(path);
        return AllRecorded && file.LinkTarget == null && Find(path) is { } left && IsAsLeft(file, left);
    }
}
