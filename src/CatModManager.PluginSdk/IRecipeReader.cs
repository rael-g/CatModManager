using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>Reads a kind of file that says how to recreate a profile.</summary>
public interface IRecipeReader
{
    /// <param name="folder">The file, extracted.</param>
    bool CanRead(string folder);

    /// <summary>
    /// Called only for a folder <see cref="CanRead"/> took. CMM holds the answer to the rules of a
    /// recipe file from a stranger.
    /// </summary>
    /// <param name="folder">The file, extracted. Its content is from a stranger.</param>
    /// <param name="workFolder">
    /// Empty and writable, for files the reader makes. The files of the answer are under one of the
    /// two folders, and both stay for as long as the answer is used.
    /// </param>
    /// <exception cref="System.IO.InvalidDataException">
    /// The folder cannot be read; the message is shown to the user.
    /// </exception>
    RecipeReading Read(string folder, string workFolder);
}

/// <param name="Files">
/// The files that go with the recipe, such as the packages its <see cref="RecipePackageEntry.LocalFile"/>
/// names.
/// </param>
public sealed record RecipeReading(Recipe Recipe, IReadOnlyList<RecipeAttachment> Files);
