using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>A mod the game already has, with the install data of each of its packages.</summary>
public sealed record GameMod(
    long Id, string Name, string Version, IReadOnlyList<RecipePackageEntry> Packages, string Folder = "");

public sealed record DownloadedFile(string Path, string? Sha256, string? Md5);

/// <summary>The game a recipe is imported into.</summary>
public sealed record ImportTarget
{
    public string? Definition { get; init; }
    public string ExecutablePath { get; init; } = "";
    public string GameFolder { get; init; } = "";

    /// <summary>The domain of the game definition on Nexus Mods, or null.</summary>
    public string? NexusDomain { get; init; }

    /// <summary>What a download source says of the domain of the recipe, which counts over the above.</summary>
    public bool? ListIsForIt { get; init; }
    public IReadOnlyList<MountPointDef> MountPoints { get; init; } = [];
    public IReadOnlyList<GameMod> Mods { get; init; } = [];

    /// <summary>What is in the downloads folder.</summary>
    public IReadOnlyList<DownloadedFile> Downloads { get; init; } = [];

    /// <summary>The ids of the download sources installed.</summary>
    public IReadOnlyCollection<string> Sources { get; init; } = [];

    /// <summary>The ids of the plugins installed.</summary>
    public IReadOnlyCollection<string> Plugins { get; init; } = [];

    /// <summary>Whether names have to be ones Windows takes.</summary>
    public bool WindowsNames { get; init; } = OperatingSystem.IsWindows();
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

    /// <summary>A side has no hash, and both came from the same origin.</summary>
    Origin,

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
    IReadOnlyList<PlannedPackage> Packages)
{
    /// <summary>Why the mod of the recipe was taken as one with no result, or null.</summary>
    public string? NoResultBecause { get; init; }

    /// <summary>The folder of the mod the game has, when it is enabled.</summary>
    public string? ExistingFolder { get; init; }
}

public enum MountPointAction { Use, Create, ChooseFolder }

/// <param name="Id">The mount point of the game, when it has one.</param>
/// <param name="Folder">The folder of that mount point, for the user to see and change.</param>
public sealed record PlannedMountPoint(
    RecipeMountPoint MountPoint, MountPointAction Action, string? Id, string? Folder = null);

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
            throw new RecipeException("This recipe is for another game " +
                $"({(recipe.Game.Executable.Length > 0 ? recipe.Game.Executable : recipe.Game.NexusDomain)}).");

        var usable = recipe.Mods.Select(mod => Usable(mod, target.WindowsNames)).ToList();
        var wanted = Enumerable.Range(0, usable.Count)
            .Where(i => !usable[i].Mod.Optional || (chosen?.Contains(i) ?? false))
            .ToHashSet();
        var matches = Matches(usable.Select(u => u.Mod).ToList(), target, wanted);
        var names = new FreeNames(target.Mods.Select(m => m.Name));
        var downloads = new Downloads(target.Downloads);

        var mods = usable.Select((each, i) =>
        {
            var (mod, why) = each;
            PlannedMod planned;
            if (matches.TryGetValue(i, out var match))
                planned = new PlannedMod(mod, ModAction.Enable, match.Mod.Name, match.Mod.Id, match.By, [])
                    { ExistingFolder = match.Mod.Folder };
            else if (!wanted.Contains(i))
                planned = new(mod, ModAction.LeaveOut, mod.Name, null, null, []);
            else
            {
                IReadOnlyList<RecipePackageEntry> entries = mod.Packages.Count > 0 ? mod.Packages : [new()];
                planned = new(mod, ModAction.Install, names.Take(mod), null, null,
                              entries.Select(e => From(e, target, downloads)).ToList());
            }
            return planned with { NoResultBecause = why };
        }).ToList();

        return new ImportPlan(
            mods,
            recipe.MountPoints.Select(mp => Place(mp, target)).ToList(),
            recipe.PluginData.Keys.Except(target.Plugins, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The mod of the game that is this one, or null.</summary>
    internal static GameMod? SameAmong(RecipeMod wanted, IReadOnlyList<GameMod> mods) =>
        Matches([wanted], new ImportTarget { Mods = mods }, new HashSet<int> { 0 })
            .TryGetValue(0, out var match) ? match.Mod : null;

    private static (RecipeMod Mod, string? Why) Usable(RecipeMod mod, bool windows)
    {
        var refused = mod.Packages.SelectMany(p => p.Result ?? [])
            .SelectMany(m => new[] { m.Source, m.Destination })
            .Concat(mod.Packages.SelectMany(p => p.Contents ?? []).Select(f => f.Destination))
            .FirstOrDefault(path => !RecipeRules.Takes(path, windows));
        return refused == null
            ? (mod, null)
            : (mod with { Packages = mod.Packages.Select(p => p with { Result = null, Contents = null }).ToList() },
               $"'{refused}' is a name this system does not accept");
    }

    private static bool IsSameGame(RecipeGame game, ImportTarget target)
    {
        var definition = target.Definition is NoDefinition or "" ? null : target.Definition;
        if (game.Definition != null && definition != null)
            return string.Equals(game.Definition, definition, StringComparison.OrdinalIgnoreCase);

        if (game.Executable.Length == 0)
            return target.ListIsForIt ?? string.Equals(game.NexusDomain, target.NexusDomain, StringComparison.OrdinalIgnoreCase);

        var executable = target.ExecutablePath.Replace('\\', '/').Split('/')[^1];
        return string.Equals(game.Executable, executable, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Which mod of the game stands for which of the recipe. Each stands for one at most, and the
    /// surest matches are taken first, so that a weaker one does not use up a mod another matches.
    /// </summary>
    private static Dictionary<int, (GameMod Mod, SameModBy By)> Matches(
        IReadOnlyList<RecipeMod> recipe, ImportTarget target, IReadOnlySet<int> wanted)
    {
        var had = target.Mods
            .SelectMany(mod => Keys(mod.Packages, mod.Name, mod.Version), (mod, key) => (key, mod))
            .ToLookup(pair => pair.key, pair => pair.mod);

        var candidates =
            from i in wanted
            from mod in Keys(recipe[i].Packages, recipe[i].Name, recipe[i].Version).SelectMany(k => had[k]).Distinct()
            let same = Same(recipe[i], mod)
            where same != null
            orderby same,
                string.Equals(mod.Name, recipe[i].Name, StringComparison.OrdinalIgnoreCase) ? 0 : 1, i
            select (Index: i, Mod: mod, By: same.Value);

        var matches = new Dictionary<int, (GameMod, SameModBy)>();
        var used = new HashSet<long>();
        foreach (var (index, mod, by) in candidates)
        {
            if (matches.ContainsKey(index) || used.Contains(mod.Id)) continue;
            used.Add(mod.Id);
            matches[index] = (mod, by);
        }
        return matches;
    }

    /// <summary>
    /// What a mod can be found by. Two that are the same share one: the hash or the origin of the
    /// first package, or name and version when neither has a package.
    /// </summary>
    private static IEnumerable<string> Keys(
        IReadOnlyList<RecipePackageEntry> packages, string name, string version)
    {
        if (!packages.Any(IsIdentified))
        {
            yield return $"name:{name.ToUpperInvariant()}\n{version.ToUpperInvariant()}";
            yield break;
        }

        if (packages[0].File?.Sha256 is { } sha256) yield return "sha256:" + sha256.ToUpperInvariant();
        if (packages[0].File?.Md5 is { } md5) yield return "md5:" + md5.ToUpperInvariant();
        if (packages[0].Origin is { } origin) yield return $"origin:{origin.Source}\n{origin.Reference}";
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
        bool byOrigin = false;
        foreach (var (one, other) in wanted.Packages.Zip(had.Packages))
        {
            if (HaveAHashInCommon(one.File, other.File))
            {
                if (!one.File!.SameAs(other.File!.Sha256, other.File.Md5)) return null;
            }
            else if (one.Origin != null && one.Origin == other.Origin) byOrigin = true;
            else return null;

            if (one.Result == null || other.Result == null) by = SameModBy.Package;
            else if (!Moves(one).SequenceEqual(Moves(other), StringComparer.OrdinalIgnoreCase)) return null;
        }
        return byOrigin ? SameModBy.Origin : by;
    }

    private static bool HaveAHashInCommon(RecipePackageFile? one, RecipePackageFile? other) =>
        (one?.Sha256 != null && other?.Sha256 != null) || (one?.Md5 != null && other?.Md5 != null);

    private static bool IsIdentified(RecipePackageEntry entry) =>
        entry.Origin != null || entry.File is { Sha256: not null } or { Md5: not null };

    private static IEnumerable<string> Moves(RecipePackageEntry entry) =>
        entry.Result!.Select(m => $"{m.Source.Replace('\\', '/')}\n{m.Destination.Replace('\\', '/')}");

    private static PlannedPackage From(RecipePackageEntry entry, ImportTarget target, Downloads downloads)
    {
        if (entry.File != null && downloads.PathOf(entry.File) is { } downloaded)
            return new(entry, PackageSource.DownloadsFolder, downloaded);
        if (entry.LocalFile != null) return new(entry, PackageSource.Recipe, entry.LocalFile);
        return entry.Origin != null && target.Sources.Contains(entry.Origin.Source)
            ? new(entry, PackageSource.Download)
            : new(entry, PackageSource.PointAtFile);
    }

    private static PlannedMountPoint Place(RecipeMountPoint wanted, ImportTarget target)
    {
        var path = wanted.Path == null
            ? null
            : RecipeMountPath.InGame(new MountPointDef("", "", wanted.Path), target.GameFolder);
        var had = target.MountPoints.FirstOrDefault(mp =>
        {
            var inGame = RecipeMountPath.InGame(mp, target.GameFolder);
            return path == null
                ? inGame == null && string.Equals(mp.Name, wanted.Name, StringComparison.OrdinalIgnoreCase)
                : string.Equals(inGame, path, StringComparison.OrdinalIgnoreCase);
        });

        if (had != null)
            return new(wanted, MountPointAction.Use, had.Id, had.ResolveAbsolute(target.GameFolder));
        return new(wanted, path == null ? MountPointAction.ChooseFolder : MountPointAction.Create, null);
    }

    private sealed class Downloads(IReadOnlyList<DownloadedFile> files)
    {
        private readonly ILookup<string?, DownloadedFile> _sha256 =
            files.ToLookup(f => f.Sha256, StringComparer.OrdinalIgnoreCase);
        private readonly ILookup<string?, DownloadedFile> _md5 =
            files.ToLookup(f => f.Md5, StringComparer.OrdinalIgnoreCase);

        public string? PathOf(RecipePackageFile wanted)
        {
            var bySha256 = wanted.Sha256 == null ? [] : _sha256[wanted.Sha256];
            var byMd5 = wanted.Md5 == null ? [] : _md5[wanted.Md5];
            return bySha256.Concat(byMd5).FirstOrDefault(f => wanted.SameAs(f.Sha256, f.Md5))?.Path;
        }
    }

    /// <summary>Gives each new mod a name no other has: its own, with its version, or a number.</summary>
    private sealed class FreeNames(IEnumerable<string> names)
    {
        private readonly HashSet<string> _taken = new(names, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _numbers = new(StringComparer.OrdinalIgnoreCase);

        public string Take(RecipeMod mod)
        {
            if (_taken.Add(mod.Name)) return mod.Name;

            var versioned = $"{mod.Name} {mod.Version}".Trim();
            if (_taken.Add(versioned)) return versioned;

            int number = _numbers.GetValueOrDefault(mod.Name, 1);
            string numbered;
            do numbered = $"{mod.Name} ({++number})";
            while (!_taken.Add(numbered));
            _numbers[mod.Name] = number;
            return numbered;
        }
    }
}
