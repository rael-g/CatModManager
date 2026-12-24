using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>What a mod of a recipe takes on the other side, from the best to the worst.</summary>
public enum ExportState
{
    /// <summary>Downloads and installs by itself.</summary>
    Complete,

    /// <summary>The user points at the file, the hash confirms it, and it installs by itself.</summary>
    NoOrigin,

    /// <summary>Downloads by itself, and the user answers the installer.</summary>
    NoResult,

    /// <summary>Name and version, for the user to look for.</summary>
    Neither,
}

public static class ExportStates
{
    public static ExportState Of(RecipeMod mod) =>
        mod.Packages.Count == 0 ? ExportState.Neither : mod.Packages.Max(Of);

    /// <summary>A result is of no use when neither a source nor a hash says which file it is of.</summary>
    private static ExportState Of(RecipePackageEntry package) =>
        (package.Origin != null, package.Result != null || package.Contents != null) switch
        {
            (true, true) => ExportState.Complete,
            (true, false) => ExportState.NoResult,
            (false, true) when package.File is { Sha256: not null } or { Md5: not null } => ExportState.NoOrigin,
            _ => ExportState.Neither,
        };
}
