using System;
using System.IO;
using System.Linq;

namespace CatModManager.VirtualFileSystem;

/// <summary>
/// The temporary name a copy is made under. Whatever still has it is what a process that died in the
/// copy left behind, and the original is where it was.
/// </summary>
public static class PartialCopy
{
    private const string Prefix = ".cmm-partial-";

    public static string Beside(string destination) =>
        Path.Combine(Path.GetDirectoryName(destination)!, Prefix + Guid.NewGuid().ToString("N"));

    /// <summary>Whether the entry is such a copy, or is inside one.</summary>
    public static bool Holds(string relativePath) =>
        relativePath.Split('/', '\\').Any(part => part.StartsWith(Prefix, StringComparison.Ordinal));
}
