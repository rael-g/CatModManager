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

/// <summary>How a mod was installed.</summary>
public sealed record InstallData
{
    /// <summary>Null for a mod installed from a folder.</summary>
    public InstallPackage? Package { get; init; }

    public ModOrigin? Origin { get; init; }

    /// <summary>The moves from the package to the mod folder, in the order they were copied.</summary>
    public IReadOnlyList<FileMove>? Result { get; init; }

    public InstallerChoices? Choices { get; init; }
}
