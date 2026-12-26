using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>A copy over a mod that is already installed.</summary>
/// <param name="ModName">As the log names it.</param>
/// <param name="Installed">The data of each package the mod has.</param>
/// <param name="Update">
/// Whether the copy is a new version, which brings its own spelling of names and may take the place
/// of what the previous one left. A package joined to the mod keeps the spelling that is there and
/// removes nothing.
/// </param>
/// <param name="Package">The name of the file or folder being copied, for the log of a join.</param>
public sealed record OverMod(string ModName, IReadOnlyList<InstallData> Installed, bool Update, string Package)
{
    /// <summary>Whether the copy got as far as changing the mod folder. Until then the mod is as it was.</summary>
    public bool Written { get; internal set; }
}

/// <summary>What copying over a mod has to settle, so that it does not stop half way.</summary>
internal sealed class ModOverwrite
{
    private readonly string _folder;
    private readonly OverMod _over;
    private readonly InstalledFiles _installed;
    private readonly ILogService _log;
    private readonly IOwnWrites? _writes;

    /// <summary>The spelling each name got in this copy, so that one copy never renames it twice.</summary>
    private readonly Dictionary<string, string> _spelled = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _brought = new(StringComparer.Ordinal);

    private readonly Func<string, bool> _isThere;
    private readonly Dictionary<string, ILookup<string, string>> _listed = new(StringComparer.Ordinal);

    /// <param name="isThere">
    /// Whether the disk has something at a path, which one that ignores case answers for any spelling.
    /// </param>
    public ModOverwrite(
        string folder, OverMod over, ILogService log, IOwnWrites? writes, Func<string, bool>? isThere = null)
    {
        _isThere = isThere ?? Path.Exists;
        _folder = folder;
        _over = over;
        _installed = new InstalledFiles(folder, over.Installed);
        _log = log;
        _writes = writes;
    }

    public static string Replaced(string modName, string path) =>
        Changed($"Updating '{modName}'", path);

    private static string Changed(string operation, string path) =>
        $"{operation}: replaced '{path}', which had been changed since it was installed.";

    private static string NotInstalled(string operation, string path) =>
        $"{operation}: replaced '{path}', which no install had put there.";

    /// <summary>
    /// Checks that every file and folder of the copy can be where it goes, and then removes what an
    /// update may take out of the way. Nothing is touched when something cannot.
    /// </summary>
    /// <exception cref="IOException">Names what stands in the way.</exception>
    public void MakeWay(IReadOnlyList<string> files, IReadOnlyList<string> folders)
    {
        var copiedFiles = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var neededFolders = folders.Concat(files.SelectMany(Above)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (neededFolders.FirstOrDefault(copiedFiles.Contains) is { } both)
            throw new IOException($"'{_installed.Relative(both)}' comes as both a file and a folder.");

        var filesInTheWay = neededFolders.Select(Existing).Where(File.Exists).Distinct().ToList();
        var foldersInTheWay = copiedFiles.Select(Existing).Where(Directory.Exists).Distinct().ToList();

        var leaving = filesInTheWay
            .Concat(foldersInTheWay.SelectMany(FilesIn))
            .ToList();

        if (leaving.FirstOrDefault(path => !CanRemove(path)) is { } kept)
            throw new IOException(
                $"'{_installed.Relative(kept)}' is in the way, and is not a file the previous version " +
                "left unchanged. The mod was not touched.");

        _over.Written = true;
        foreach (var path in leaving)
            using (_writes?.Writing(path))
                File.Delete(path);

        foreach (var folder in foldersInTheWay)
        {
            foreach (var inner in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories)
                         .OrderByDescending(d => d.Length))
                Directory.Delete(inner);
            Directory.Delete(folder);
        }
        _listed.Clear();
    }

    /// <summary>
    /// Where to copy to. A name that differs only in case from one that is there is the same to the
    /// game: a new version renames what is there, and a joined package takes its spelling.
    /// </summary>
    public string Destination(string path)
    {
        if (!_over.Update) return Existing(path);

        var spelled = _folder;
        foreach (var part in Parts(path))
        {
            var wanted = Path.Combine(spelled, part);
            if (_spelled.TryGetValue(wanted, out var settled))
            {
                spelled = settled;
                continue;
            }

            var found = Match(spelled, part);
            if (found != wanted && _isThere(found)) Rename(found, wanted);
            _spelled[wanted] = spelled = wanted;
        }
        return spelled;
    }

    /// <summary>
    /// Says so in the log when the copy is about to overwrite a file that was edited, or that no
    /// install put there.
    /// </summary>
    public void Overwriting(string destination)
    {
        var file = new FileInfo(destination);
        if (!_brought.Add(destination) || !file.Exists) return;

        var operation = _over.Update ? $"Updating '{_over.ModName}'" : $"Joining '{_over.Package}' to '{_over.ModName}'";
        var path = _installed.Relative(destination);
        if (_installed.Find(destination) is not { } left)
        {
            if (_installed.AllRecorded) _log.Log(NotInstalled(operation, path));
        }
        else if (!InstalledFiles.IsAsLeft(file, left))
            _log.Log(Changed(operation, path));
    }

    private void Rename(string from, string to)
    {
        // Through a third name: not every filesystem takes a change of case alone.
        var aside = from + ".cmm-" + Guid.NewGuid().ToString("N");
        if (File.Exists(from))
        {
            using (_writes?.Writing(from))
            {
                File.Move(from, aside);
                File.Move(aside, to);
            }
        }
        else
        {
            Directory.Move(from, aside);
            Directory.Move(aside, to);
        }
        _listed.Clear();
    }

    private bool CanRemove(string path) =>
        _over.Update && _installed.CanDelete(path) && !Above(path).Any(IsLink);

    private static bool IsLink(string path) => new DirectoryInfo(path).LinkTarget != null;

    /// <summary>Everything in a folder that has to go. A link counts, and is never removable.</summary>
    private static IEnumerable<string> FilesIn(string folder)
    {
        if (IsLink(folder)) return [folder];

        return Directory.EnumerateFileSystemEntries(folder).SelectMany(entry =>
            Directory.Exists(entry) ? FilesIn(entry) : [entry]);
    }

    private IEnumerable<string> Above(string path)
    {
        for (var up = Path.GetDirectoryName(path);
             up != null && up.Length > _folder.Length;
             up = Path.GetDirectoryName(up))
            yield return up;
    }

    private string[] Parts(string path)
    {
        var relative = Path.GetRelativePath(_folder, path);
        return relative == "." ? [] : relative.Split(Path.DirectorySeparatorChar);
    }

    /// <summary>The path as what is there spells it.</summary>
    private string Existing(string path) => Parts(path).Aggregate(_folder, Match);

    private string Match(string folder, string name)
    {
        var exact = Path.Combine(folder, name);
        var isThere = _isThere(exact);
        if (!Directory.Exists(folder)) return exact;

        if (!isThere || !_listed.TryGetValue(folder, out var entries))
            _listed[folder] = entries = Directory.EnumerateFileSystemEntries(folder)
                .ToLookup(entry => Path.GetFileName(entry), StringComparer.OrdinalIgnoreCase);

        var spellings = entries[name];
        return spellings.Contains(exact) ? exact : spellings.Order(StringComparer.Ordinal).FirstOrDefault() ?? exact;
    }
}
