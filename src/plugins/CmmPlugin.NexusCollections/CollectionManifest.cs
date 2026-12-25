using CatModManager.PluginSdk;

namespace CmmPlugin.NexusCollections;

/// <summary>What a collection asks for, in the terms the translation needs.</summary>
public sealed record CollectionManifest
{
    /// <summary>The Nexus domain of the game.</summary>
    public string Domain { get; init; } = "";

    public string? Instructions { get; init; }

    public IReadOnlyList<CollectionMod> Mods { get; init; } = [];
    public IReadOnlyList<CollectionRule> Rules { get; init; } = [];

    /// <summary>In load order.</summary>
    public IReadOnlyList<CollectionPlugin> Plugins { get; init; } = [];

    public IReadOnlyList<CollectionExtra> Extras { get; init; } = [];

    /// <summary>Parts of the manifest that are not read, by name.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];
}

public sealed record CollectionMod(string Name, string Version, CollectionSource Source)
{
    public bool Optional { get; init; }
    public string? Instructions { get; init; }
    public FomodPreset? Choices { get; init; }

    /// <summary>The files the mod folder ends up with, when the collection lists them.</summary>
    public IReadOnlyList<RecipeContentFile>? Files { get; init; }
}

public abstract record CollectionSource
{
    private CollectionSource() { }

    public string? FileName { get; init; }
    public long? Size { get; init; }
    public string? Md5 { get; init; }

    /// <param name="Domain">"" for the game of the collection.</param>
    public sealed record NexusFile(string Domain, int ModId, long FileId) : CollectionSource;

    /// <summary>A package made from what the collection holds.</summary>
    /// <param name="Path">The package on disk.</param>
    public sealed record Bundled(string Path) : CollectionSource
    {
        public string? Sha256 { get; init; }
        public IReadOnlyList<FileMove>? Result { get; init; }
    }

    /// <summary>A page, or instructions, for the user to follow.</summary>
    public sealed record Elsewhere(string? Url, string Instructions) : CollectionSource;
}

/// <summary>That one mod is installed before or after another, both by their position in the manifest.</summary>
public sealed record CollectionRule(int Mod, bool Before, int Other);

public sealed record CollectionPlugin(string Name, bool Enabled);

public enum ExtraKind
{
    LootRules, IniTweaks, Tools, BinaryPatches, FileOverrides, ModTypes, ConflictRules, ProvidesRules, UnknownRules,
}

/// <summary>Something a collection asks for that CMM does not do.</summary>
/// <param name="Mods">The positions of the mods it is for.</param>
public sealed record CollectionExtra(ExtraKind Kind, IReadOnlyList<int> Mods);
