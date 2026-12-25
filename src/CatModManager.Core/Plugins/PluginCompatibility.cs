using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Plugins;

/// <summary>The versions this application gives a plugin.</summary>
/// <param name="Shared">The version of each shared assembly other than those of the SDK, by name.</param>
public sealed record HostVersions(Version Sdk, IReadOnlyDictionary<string, Version> Shared)
{
    public static HostVersions OfThisApp() => new(
        typeof(ICmmPlugin).Assembly.GetName().Version!,
        SharedLibraries.Assemblies
            .Where(name => !name.StartsWith("CatModManager.", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(name => name, name => Assembly.Load(name).GetName().Version!,
                StringComparer.OrdinalIgnoreCase));

    /// <returns>
    /// Why an assembly built against these versions cannot load here, or null when it can. Only its
    /// metadata is read.
    /// </returns>
    public string? Problem(string dllPath)
    {
        using var file = File.OpenRead(dllPath);
        using var image = new PEReader(file);
        var reader = image.GetMetadataReader();

        foreach (var handle in reader.AssemblyReferences)
        {
            var reference = reader.GetAssemblyReference(handle);
            var name = reader.GetString(reference.Name);
            var made = reference.Version;

            if (string.Equals(name, SharedLibraries.Sdk, StringComparison.OrdinalIgnoreCase))
            {
                if (SdkProblem(made) is { } problem) return problem;
            }
            else if (Shared.TryGetValue(name, out var here) && (made.Major != here.Major || Newer(made, here)))
                return Made(name, made, here);
        }
        return null;
    }

    /// <returns>Why what was made for this version of the SDK cannot load here, or null when it can.</returns>
    public string? SdkProblem(Version made) =>
        Breaks(made, Sdk) || Newer(made, Sdk) ? Made("SDK", made, Sdk) : null;

    private static bool Breaks(Version made, Version here) =>
        made.Major != here.Major || here.Major == 0 && made.Minor != here.Minor;

    private static bool Newer(Version made, Version here) =>
        new Version(made.Major, made.Minor, made.Build).CompareTo(new Version(here.Major, here.Minor, here.Build)) > 0;

    private static string Made(string what, Version made, Version here)
    {
        var numbers = made.Major == here.Major && made.Minor == here.Minor ? 3 : 2;
        return $"Made for {what} {made.ToString(numbers)}, this CMM has {here.ToString(numbers)}";
    }
}
