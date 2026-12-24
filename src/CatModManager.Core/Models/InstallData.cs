using System;
using System.Collections.Generic;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Models;

/// <summary>
/// The file a mod was installed from. A mod installed before install data was kept may know only the name.
/// </summary>
public sealed record InstallPackage(string FileName, long? Size = null, string? Sha256 = null, string? Md5 = null)
{
    /// <summary>By SHA-256 when both have it, otherwise by MD5.</summary>
    public bool SameAs(InstallPackage other) =>
        Sha256 != null && other.Sha256 != null
            ? string.Equals(Sha256, other.Sha256, StringComparison.OrdinalIgnoreCase)
            : Md5 != null && string.Equals(Md5, other.Md5, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A file of the mod folder as an install left it.</summary>
/// <param name="Path">Relative to the mod folder, backslash-separated.</param>
/// <param name="Modified">Last write time, in UTC ticks.</param>
public sealed record InstalledFile(string Path, long Size, long Modified);

/// <summary>One package installed into a mod. A mod joined from several has one of these for each.</summary>
public sealed record InstallData
{
    /// <summary>Null for a mod installed from a folder.</summary>
    public InstallPackage? Package { get; init; }

    public ModOrigin? Origin { get; init; }

    /// <summary>The files copied from the package to the mod folder, in the order they were copied.</summary>
    public IReadOnlyList<FileMove>? Result { get; init; }

    /// <summary>What was on disk at each destination of <see cref="Result"/>. It is not portable.</summary>
    public IReadOnlyList<InstalledFile>? Files { get; init; }

    public DateTimeOffset? InstalledAt { get; init; }

    public InstallerChoices? Choices { get; init; }
}
