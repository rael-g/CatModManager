using System;
using System.Collections.Generic;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>What a <c>.cmmrecipe</c> says: how to recreate a profile somewhere else.</summary>
public sealed record Recipe
{
    public const int CurrentFormat = 1;

    public int Format { get; init; } = CurrentFormat;
    public RecipeGame Game { get; init; } = new(null, "");

    /// <summary>In the order of the profile, first first.</summary>
    public IReadOnlyList<RecipeMod> Mods { get; init; } = [];

    public IReadOnlyList<RecipeMountPoint> MountPoints { get; init; } = [];

    /// <summary>The JSON of each value, by plugin id and key.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> PluginData { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    public IReadOnlyList<RecipeNotApplied> NotApplied { get; init; } = [];
}

/// <param name="Definition">The id of the game definition, or null without one.</param>
/// <param name="Executable">The file name of the executable.</param>
public sealed record RecipeGame(string? Definition, string Executable);

public sealed record RecipeMod
{
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";

    /// <summary>The main group first.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    public bool Pinned { get; init; }

    /// <summary>A position in <see cref="Recipe.MountPoints"/>, or null for the game's default.</summary>
    public int? MountPoint { get; init; }

    public bool Optional { get; init; }

    /// <summary>In the order they are installed. Empty when nothing is known about the install.</summary>
    public IReadOnlyList<RecipePackageEntry> Packages { get; init; } = [];
}

/// <summary>One package of a mod and how it was installed.</summary>
public sealed record RecipePackageEntry
{
    public RecipePackageFile? File { get; init; }
    public ModOrigin? Origin { get; init; }

    /// <summary>From the package to the mod folder, by file, in the order they are copied.</summary>
    public IReadOnlyList<FileMove>? Result { get; init; }

    public InstallerChoices? Choices { get; init; }

    /// <summary>An entry of the recipe's own zip, under <c>local/</c>, that holds the package.</summary>
    public string? LocalFile { get; init; }

    public RecipePage? Page { get; init; }
}

public sealed record RecipePackageFile(string Name, long? Size = null, string? Sha256 = null, string? Md5 = null)
{
    /// <summary>By SHA-256 when both have it, otherwise by MD5.</summary>
    public bool SameAs(string? sha256, string? md5) =>
        Sha256 != null && sha256 != null
            ? string.Equals(Sha256, sha256, StringComparison.OrdinalIgnoreCase)
            : Md5 != null && string.Equals(Md5, md5, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Where the user looks for a file that no source can fetch.</summary>
public sealed record RecipePage(string Url, string Text);

/// <param name="Path">
/// Relative to the game folder with '/', "" for the folder itself, or null for one outside it.
/// </param>
public sealed record RecipeMountPoint(string Name, string? Path);

/// <summary>Something the recipe asks for that is not done, and for which mods.</summary>
public sealed record RecipeNotApplied(string What, IReadOnlyList<string> Mods);
