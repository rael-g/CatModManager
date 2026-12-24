using System;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

internal static class RecipePackageFiles
{
    /// <summary>By SHA-256 when both have it, otherwise by MD5.</summary>
    public static bool SameAs(this RecipePackageFile file, string? sha256, string? md5) =>
        file.Sha256 != null && sha256 != null
            ? string.Equals(file.Sha256, sha256, StringComparison.OrdinalIgnoreCase)
            : file.Md5 != null && string.Equals(file.Md5, md5, StringComparison.OrdinalIgnoreCase);
}
