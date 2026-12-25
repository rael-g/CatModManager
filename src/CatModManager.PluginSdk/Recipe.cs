using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>
/// How to recreate a profile somewhere else. CMM writes one when a profile is exported, and a plugin
/// may build one from a list published elsewhere. CMM checks a recipe from anywhere before using it,
/// and refuses one that breaks what is said here.
/// </summary>
public sealed record Recipe
{
    /// <summary>The format this version of CMM writes, and the newest it reads.</summary>
    public const int CurrentFormat = 1;

    public int Format { get; init; } = CurrentFormat;
    public RecipeGame Game { get; init; } = new(null, "");

    /// <summary>
    /// What whoever made the list has to say about the whole of it, shown before importing. Plain
    /// text from a stranger: neither markup nor addresses in it are acted on.
    /// </summary>
    public string? Instructions { get; init; }

    /// <summary>In the order of the mod list: a mod overwrites the ones after it.</summary>
    public IReadOnlyList<RecipeMod> Mods { get; init; } = [];

    /// <summary>The mount points the mods name.</summary>
    public IReadOnlyList<RecipeMountPoint> MountPoints { get; init; } = [];

    /// <summary>The data of plugins for the profile: the JSON of each value, by plugin id and key.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> PluginData { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>What the list asks for that is not done. The user is told before importing.</summary>
    public IReadOnlyList<RecipeNotApplied> NotApplied { get; init; } = [];
}

/// <summary>The game a recipe is for. CMM refuses to import it into another.</summary>
/// <param name="Definition">The id of CMM's game definition, or null without one.</param>
/// <param name="Executable">
/// The file name of the executable, with no folder, or "" when only <paramref name="NexusDomain"/> is known.
/// </param>
/// <param name="NexusDomain">The domain of the game on Nexus Mods, for a list published there.</param>
public sealed record RecipeGame(string? Definition, string Executable, string? NexusDomain = null);

public sealed record RecipeMod
{
    public string Name { get; init; } = "";

    /// <summary>"" when the mod has none.</summary>
    public string Version { get; init; } = "";

    /// <summary>The main group first.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    public bool Pinned { get; init; }

    /// <summary>A position in <see cref="Recipe.MountPoints"/>, or null for the game's default.</summary>
    public int? MountPoint { get; init; }

    /// <summary>What whoever made the list has to say about the mod, shown with it.</summary>
    public string? Instructions { get; init; }

    /// <summary>Installed only when the user ticks it.</summary>
    public bool Optional { get; init; }

    /// <summary>In the order they are installed. Empty when nothing is known about the install.</summary>
    public IReadOnlyList<RecipePackageEntry> Packages { get; init; } = [];
}

/// <summary>One package of a mod and how it is installed. Everything is optional.</summary>
public sealed record RecipePackageEntry
{
    public RecipePackageFile? File { get; init; }

    /// <summary>Where a download source finds the file. Nothing else is ever downloaded.</summary>
    public ModOrigin? Origin { get; init; }

    /// <summary>
    /// The files copied from the package to the mod folder, in order; a later one overwrites an
    /// earlier one. With it the install repeats without any installer. Neither side may leave its
    /// folder.
    /// </summary>
    public IReadOnlyList<FileMove>? Result { get; init; }

    /// <summary>
    /// Instead of <see cref="Result"/>, when only the files of the mod folder are known: each is taken
    /// from whichever file of the package has its content. When the package lacks one of them, the
    /// mod counts as having no result.
    /// </summary>
    public IReadOnlyList<RecipeContentFile>? Contents { get; init; }

    /// <summary>The answers for the installer, used when there is no <see cref="Result"/>.</summary>
    public InstallerChoices? Choices { get; init; }

    /// <summary>
    /// The package when it comes with the recipe: the <see cref="RecipeAttachment.Entry"/> of it,
    /// under <see cref="RecipeAttachment.LocalFolder"/>.
    /// </summary>
    public string? LocalFile { get; init; }

    /// <summary>Where the user looks for the file, when no source can fetch it.</summary>
    public RecipePage? Page { get; init; }
}

/// <param name="Name">The file name, with no folder.</param>
/// <param name="Sha256">In hexadecimal, as <paramref name="Md5"/> is.</param>
public sealed record RecipePackageFile(string Name, long? Size = null, string? Sha256 = null, string? Md5 = null);

/// <param name="Url">
/// An http or https address, opened only when the user clicks it, or null when there are only
/// instructions.
/// </param>
/// <param name="Text">What the user has to do. May be "" when there is an address.</param>
public sealed record RecipePage(string? Url, string Text);

/// <summary>One file of a mod folder, known by its content.</summary>
/// <param name="Destination">Its path in the mod folder.</param>
/// <param name="Md5">In hexadecimal.</param>
public sealed record RecipeContentFile(string Destination, string Md5);

/// <param name="Name">What the mount point is called.</param>
/// <param name="Path">
/// Relative to the game folder with '/', "" for the folder itself, or null for one outside it.
/// </param>
public sealed record RecipeMountPoint(string Name, string? Path);

/// <param name="What">What is asked for, in words for the user.</param>
/// <param name="Mods">The names of the mods it is asked for, or none when it is not about mods.</param>
public sealed record RecipeNotApplied(string What, IReadOnlyList<string> Mods);

/// <summary>A file that goes with a recipe.</summary>
/// <param name="Entry">Its name inside the recipe, under <c>files/</c> or <see cref="LocalFolder"/>.</param>
/// <param name="Path">The file on disk.</param>
public sealed record RecipeAttachment(string Entry, string Path)
{
    /// <summary>Where the packages that come with a recipe go.</summary>
    public const string LocalFolder = "local/";
}
