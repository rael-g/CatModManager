using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <param name="Result">Null when the package lacks a file.</param>
/// <param name="Missing">The destinations no file of the package has the content of.</param>
public sealed record ResolvedContents(IReadOnlyList<FileMove>? Result, IReadOnlyList<string> Missing);

/// <summary>Turns a list of files known by content into the result of an install.</summary>
public static class RecipeContents
{
    /// <summary>Of an extracted package.</summary>
    public static ResolvedContents Resolve(IReadOnlyList<RecipeContentFile> wanted, string package)
    {
        var held = Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories).ToDictionary(
            path => Path.GetRelativePath(package, path).Replace('/', '\\'),
            path =>
            {
                using var file = File.OpenRead(path);
                return Convert.ToHexString(MD5.HashData(file));
            });
        return Resolve(wanted, held);
    }

    /// <summary>
    /// Among files with the same content, the one whose path ends most like the destination is taken,
    /// and the first by name between equals.
    /// </summary>
    /// <param name="held">The MD5 of each file of the package, by its path in it.</param>
    public static ResolvedContents Resolve(
        IReadOnlyList<RecipeContentFile> wanted, IReadOnlyDictionary<string, string> held)
    {
        var byContent = held.ToLookup(f => f.Value, f => f.Key, StringComparer.OrdinalIgnoreCase);
        var moves = new List<FileMove>();
        var missing = new List<string>();

        foreach (var file in wanted)
        {
            var source = byContent[file.Md5]
                .OrderByDescending(path => SharedEnd(path, file.Destination))
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ThenBy(path => path, StringComparer.Ordinal)
                .FirstOrDefault();

            if (source == null) missing.Add(file.Destination);
            else moves.Add(new FileMove(source, file.Destination));
        }

        return new ResolvedContents(missing.Count == 0 ? moves : null, missing);
    }

    /// <summary>How many names the two paths end with in common.</summary>
    private static int SharedEnd(string one, string other)
    {
        var first = one.Split('/', '\\');
        var second = other.Split('/', '\\');

        int shared = 0;
        while (shared < first.Length && shared < second.Length
               && string.Equals(first[^(shared + 1)], second[^(shared + 1)], StringComparison.OrdinalIgnoreCase))
            shared++;
        return shared;
    }
}
