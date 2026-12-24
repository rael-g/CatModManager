using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>The install data of a mod as the packages of a recipe, and back, in the same order.</summary>
public static class RecipeInstallData
{
    public static IReadOnlyList<RecipePackageEntry> ToEntries(IReadOnlyList<InstallData> packages) =>
        packages.Select(data => new RecipePackageEntry
        {
            File = data.Package is { } file
                ? new RecipePackageFile(file.FileName, file.Size, file.Sha256, file.Md5)
                : null,
            Origin = data.Origin,
            Result = data.Result,
            Choices = data.Choices,
        }).ToList();

    public static IReadOnlyList<InstallData> ToInstallData(IReadOnlyList<RecipePackageEntry> packages) =>
        packages.Select(entry => new InstallData
        {
            Package = entry.File is { } file
                ? new InstallPackage(file.Name, file.Size, file.Sha256, file.Md5)
                : null,
            Origin = entry.Origin,
            Result = entry.Result,
            Choices = entry.Choices,
        }).ToList();
}
