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
/// What an install is going to copy, in the order it copies. A source may go to several destinations,
/// and several sources to one, where the later move overwrites.
///
/// A move appears once: adding one already present, same source and destination ignoring case,
/// takes it from its old position and puts it last.
/// </summary>
public sealed class FileMapping : IReadOnlyList<FileMove>
{
    private readonly List<FileMove> _moves = [];

    public FileMapping() { }

    public FileMapping(IEnumerable<FileMove> moves)
    {
        foreach (var move in moves) Add(move.Source, move.Destination);
    }

    /// <summary>Appends the move, dropping an earlier identical one.</summary>
    public void Add(string source, string destination)
    {
        _moves.RemoveAll(move => string.Equals(move.Source, source, StringComparison.OrdinalIgnoreCase)
            && string.Equals(move.Destination, destination, StringComparison.OrdinalIgnoreCase));
        _moves.Add(new FileMove(source, destination));
    }

    /// <summary>Adds every move of <paramref name="other"/>, in its order.</summary>
    public void AddRange(IEnumerable<FileMove> other)
    {
        foreach (var move in other) Add(move.Source, move.Destination);
    }

    public int Count => _moves.Count;

    public FileMove this[int index] => _moves[index];

    public IEnumerator<FileMove> GetEnumerator() => _moves.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
