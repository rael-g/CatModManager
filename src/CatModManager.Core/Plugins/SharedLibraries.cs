using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatModManager.Core.Plugins;

/// <summary>
/// The SDK and what it depends on, which a plugin always gets from the application. Written by the
/// build of the SDK package and embedded here.
/// </summary>
public static class SharedLibraries
{
    public const string Sdk = "CatModManager.PluginSdk";

    /// <summary>The version of each package the SDK depends on, by its id.</summary>
    public static IReadOnlyDictionary<string, string> Packages { get; } = Lines("SharedLibraries.txt")
        .Select(line => line.Split(' '))
        .Where(parts => parts[0] != Sdk)
        .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);

    /// <summary>The names of the assemblies of the SDK and of those packages.</summary>
    public static IReadOnlySet<string> Assemblies { get; } =
        Lines("SharedAssemblies.txt").ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Lines(string resource)
    {
        using var stream = typeof(SharedLibraries).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"{resource} is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
