using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;

namespace CatModManager.Core.Recipes;

/// <summary>A mod the game already has, with the install data of each of its packages.</summary>
public sealed record GameMod(long Id, string Name, string Version, IReadOnlyList<RecipePackageEntry> Packages);

public sealed record DownloadedFile(string Path, string? Sha256, string? Md5);

/// <summary>The game a recipe is imported into.</summary>
public sealed record ImportTarget
{
    public string? Definition { get; init; }
    public string ExecutablePath { get; init; } = "";
    public string GameFolder { get; init; } = "";
    public IReadOnlyList<MountPointDef> MountPoints { get; init; } = [];
    public IReadOnlyList<GameMod> Mods { get; init; } = [];

    /// <summary>What is in the downloads folder.</summary>
    public IReadOnlyList<DownloadedFile> Downloads { get; init; } = [];

    /// <summary>The ids of the download sources installed.</summary>
    public IReadOnlyCollection<string> Sources { get; init; } = [];

    /// <summary>The ids of the plugins installed.</summary>
    public IReadOnlyCollection<string> Plugins { get; init; } = [];
}

public enum ModAction
{
    /// <summary>The game has it.</summary>
    Enable,
    Install,

    /// <summary>Optional, and not chosen.</summary>
    LeaveOut,
}

/// <summary>Why a mod of the game was taken for a mod of the recipe.</summary>
public enum SameModBy
{
    PackageAndResult,

    /// <summary>One side has no result.</summary>
    Package,

    /// <summary>Neither has a package.</summary>
    NameAndVersion,
}

public enum PackageSource
{
    DownloadsFolder,

    /// <summary>The recipe's own zip holds it.</summary>
    Recipe,
    Download,
    PointAtFile,
}

/// <param name="Path">The file in the downloads folder, or the entry of the recipe.</param>
public sealed record PlannedPackage(RecipePackageEntry Entry, PackageSource Source, string? Path = null);

/// <param name="Name">
/// The name of the mod in the game: its own when it is enabled, and a free one when it is installed.
/// </param>
public sealed record PlannedMod(
    RecipeMod Mod, ModAction Action, string Name, long? Existing, SameModBy? SameBy,
    IReadOnlyList<PlannedPackage> Packages);

public enum MountPointAction { Use, Create, ChooseFolder }

/// <param name="Id">The mount point of the game, when it has one.</param>
public sealed record PlannedMountPoint(RecipeMountPoint MountPoint, MountPointAction Action, string? Id);

/// <summary>What importing a recipe into a game would do. Making one changes nothing.</summary>
/// <param name="Mods">In the order of the recipe.</param>
/// <param name="MountPoints">One for each of the recipe, in its order.</param>
public sealed record ImportPlan(
    IReadOnlyList<PlannedMod> Mods, IReadOnlyList<PlannedMountPoint> MountPoints,
    IReadOnlyList<string> MissingPlugins)
{
    private const string NoDefinition = "generic";

    /// <param name="chosen">The optional mods the user ticked, by position in the recipe.</param>
    /// <exception cref="RecipeException">The recipe is for another game.</exception>
    public static ImportPlan For(Recipe recipe, ImportTarget target, IReadOnlySet<int>? chosen = null)
    {
        if (!IsSameGame(recipe.Game, target))
            throw new RecipeException($"This recipe is for another game ({recipe.Game.Executable}).");

        var wanted = Enumerable.Range(0, recipe.Mods.Count)
            .Where(i => !recipe.Mods[i].Optional || (chosen?.Contains(i) ?? false))
            .ToList();
        var matches = Matches(recipe, target, wanted);
        var names = target.Mods.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var mods = recipe.Mods.Select((mod, i) =>
        {
            if (matches.TryGetValue(i, out var match))
                return new PlannedMod(mod, ModAction.Enable, match.Mod.Name, match.Mod.Id, match.By, []);
            if (!wanted.Contains(i))
                return new PlannedMod(mod, ModAction.LeaveOut, mod.Name, null, null, []);

            var name = FreeName(mod, names);
            names.Add(name);
            IReadOnlyList<RecipePackageEntry> entries = mod.Packages.Count > 0 ? mod.Packages : [new()];
            return new PlannedMod(mod, ModAction.Install, name, null, null,
                                  entries.Select(e => From(e, target)).ToList());
        }).ToList();

        return new ImportPlan(
            mods,
            recipe.MountPoints.Select(mp => Place(mp, target)).ToList(),
            recipe.PluginData.Keys.Except(target.Plugins, StringComparer.Ordinal).ToList());
    }

    private static bool IsSameGame(RecipeGame game, ImportTarget target)
    {
        var definition = target.Definition is NoDefinition or "" ? null : target.Definition;
        if (game.Definition != null && definition != null)
            return string.Equals(game.Definition, definition, StringComparison.OrdinalIgnoreCase);

        var executable = target.ExecutablePath.Replace('\\', '/').Split('/')[^1];
        return string.Equals(game.Executable, executable, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Which mod of the game stands for which of the recipe. Each stands for one at most, and the
    /// surest matches are taken first, so that a weaker one does not use up a mod another matches.
    /// </summary>
    private static Dictionary<int, (GameMod Mod, SameModBy By)> Matches(
        Recipe recipe, ImportTarget target, IReadOnlyList<int> wanted)
    {
        var candidates =
            from i in wanted
            from mod in target.Mods
            let how = Same(recipe.Mods[i], mod)
            where how != null
            orderby how, string.Equals(mod.Name, recipe.Mods[i].Name, StringComparison.OrdinalIgnoreCase) ? 0 : 1, i
            select (Index: i, Mod: mod, By: how.Value);

        var matches = new Dictionary<int, (GameMod, SameModBy)>();
        var used = new HashSet<long>();
        foreach (var (index, mod, by) in candidates)
        {
            if (matches.ContainsKey(index) || !used.Add(mod.Id)) continue;
            matches[index] = (mod, by);
        }
        return matches;
    }

    private static SameModBy? Same(RecipeMod wanted, GameMod had)
    {
        if (!wanted.Packages.Any(IsIdentified) && !had.Packages.Any(IsIdentified))
            return string.Equals(wanted.Name, had.Name, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(wanted.Version, had.Version, StringComparison.OrdinalIgnoreCase)
                ? SameModBy.NameAndVersion
                : null;

        if (wanted.Packages.Count != had.Packages.Count) return null;

        var by = SameModBy.PackageAndResult;
        foreach (var (one, other) in wanted.Packages.Zip(had.Packages))
        {
            if (one.File is not { } file || !file.SameAs(other.File?.Sha256, other.File?.Md5)) return null;
            if (one.Result == null || other.Result == null) by = SameModBy.Package;
            else if (!Moves(one).SequenceEqual(Moves(other), StringComparer.OrdinalIgnoreCase)) return null;
        }
        return by;
    }

    private static bool IsIdentified(RecipePackageEntry entry) =>
        entry.File is { Sha256: not null } or { Md5: not null };

    private static IEnumerable<string> Moves(RecipePackageEntry entry) =>
        entry.Result!.Select(m => $"{m.Source.Replace('\\', '/')}\n{m.Destination.Replace('\\', '/')}");

    private static PlannedPackage From(RecipePackageEntry entry, ImportTarget target)
    {
        var downloaded = entry.File is { } file
            ? target.Downloads.FirstOrDefault(d => file.SameAs(d.Sha256, d.Md5))
            : null;

        if (downloaded != null) return new(entry, PackageSource.DownloadsFolder, downloaded.Path);
        if (entry.LocalFile != null) return new(entry, PackageSource.Recipe, entry.LocalFile);
        return entry.Origin != null && target.Sources.Contains(entry.Origin.Source)
            ? new(entry, PackageSource.Download)
            : new(entry, PackageSource.PointAtFile);
    }

    private static string FreeName(RecipeMod mod, HashSet<string> taken)
    {
        if (!taken.Contains(mod.Name)) return mod.Name;

        var versioned = $"{mod.Name} {mod.Version}".Trim();
        if (!taken.Contains(versioned)) return versioned;

        int number = 2;
        while (taken.Contains($"{mod.Name} ({number})")) number++;
        return $"{mod.Name} ({number})";
    }

    private static PlannedMountPoint Place(RecipeMountPoint wanted, ImportTarget target)
    {
        if (wanted.Path == null) return new(wanted, MountPointAction.ChooseFolder, null);

        var path = RecipeMountPath.InGame(new MountPointDef("", "", wanted.Path), target.GameFolder);
        var had = target.MountPoints.FirstOrDefault(mp =>
            string.Equals(RecipeMountPath.InGame(mp, target.GameFolder), path, StringComparison.OrdinalIgnoreCase));
        return had != null
            ? new(wanted, MountPointAction.Use, had.Id)
            : new(wanted, MountPointAction.Create, null);
    }
}
