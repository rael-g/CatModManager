using System.Collections;
using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>
/// One thing an install copies: an archive-relative path, and where it lands under the mod root.
/// </summary>
/// <param name="Source">Archive-relative path, backslash-separated. May be a file or a folder.</param>
/// <param name="Destination">
/// Path relative to the mod root. "" installs the source at the mod root itself.
/// </param>
public readonly record struct FileMove(string Source, string Destination);

/// <summary>
/// What an install is going to copy, in the order it copies. Two moves may share a destination —
/// whichever comes later overwrites, which is how one mod is built out of several folders.
///
/// A source appears once: adding one already present is ignored, and <see cref="Add"/> says so.
/// </summary>
public sealed class FileMapping : IReadOnlyList<FileMove>
{
    private readonly List<FileMove> _moves = [];
    private readonly HashSet<string> _sources = new(StringComparer.OrdinalIgnoreCase);

    public FileMapping() { }

    public FileMapping(IEnumerable<FileMove> moves)
    {
        foreach (var move in moves) Add(move.Source, move.Destination);
    }

    /// <summary>Appends the move, unless this source is already mapped. Returns whether it was appended.</summary>
    public bool Add(string source, string destination)
    {
        if (!_sources.Add(source)) return false;
        _moves.Add(new FileMove(source, destination));
        return true;
    }

    /// <summary>Appends every move of <paramref name="other"/> that this mapping does not already have.</summary>
    public void AddRange(IEnumerable<FileMove> other)
    {
        foreach (var move in other) Add(move.Source, move.Destination);
    }

    public int Count => _moves.Count;

    public FileMove this[int index] => _moves[index];

    public IEnumerator<FileMove> GetEnumerator() => _moves.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
