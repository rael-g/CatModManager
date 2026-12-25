using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>Reads the recipe files of other kinds, which plugins know how to read.</summary>
public static class RecipeReaders
{
    /// <returns>Null when no reader takes the folder.</returns>
    /// <exception cref="RecipeException" />
    public static RecipeReading? Read(
        IEnumerable<IRecipeReader> readers, string folder, string workFolder, RecipeLimits limits)
    {
        var reader = readers.FirstOrDefault(r => Takes(r, folder));
        if (reader == null) return null;

        try
        {
            var reading = reader.Read(folder, workFolder);
            RecipeArchive.CheckAnswer(reading?.Recipe, reading?.Files, limits);
            RecipeRules.Require(reading!.Files.All(f => IsUnder(f.Path, folder) || IsUnder(f.Path, workFolder)),
                                "it names a file of this computer");
            return reading;
        }
        catch (Exception ex) when (ex is not RecipeException)
        {
            throw new RecipeException($"This recipe cannot be read: {ex.Message}", ex);
        }
    }

    private static bool Takes(IRecipeReader reader, string folder)
    {
        try { return reader.CanRead(folder); }
        catch (Exception) { return false; }
    }

    private static bool IsUnder(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar,
            StringComparison.Ordinal);
}
