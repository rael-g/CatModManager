using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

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
