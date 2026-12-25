using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <param name="Packages">The install data of the mod, in the order of the installs.</param>
public sealed record ExportMod(
    string Name, string Version, IReadOnlyList<string> Groups, bool Pinned, bool Enabled, string? MountPointId,
    IReadOnlyList<RecipePackageEntry> Packages);

/// <summary>One file of a capture folder the user chose to include.</summary>
/// <param name="Relative">Its path in the capture folder.</param>
public sealed record ExportOverride(string? MountPointId, string Relative, string Path);

/// <summary>A profile as it is on this machine.</summary>
public sealed record ExportProfile
{
    public string? Definition { get; init; }
    public string ExecutablePath { get; init; } = "";
    public string GameFolder { get; init; } = "";
    /// <summary>Folders of this machine that must not be named, the home folder among them.</summary>
    public IReadOnlyList<string> PrivateFolders { get; init; } = [];

    /// <summary>The default first.</summary>
    public IReadOnlyList<MountPointDef> MountPoints { get; init; } = [];

    public IReadOnlyList<ExportMod> Mods { get; init; } = [];
    public IReadOnlyList<ExportOverride> Overrides { get; init; } = [];

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> PluginData { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>The plugins whose data already lacks a value that could not be trimmed.</summary>
    public IReadOnlyList<string> PluginDataFailed { get; init; } = [];

    /// <summary>The plugins whose data was left out because they are not loaded.</summary>
    public IReadOnlyList<string> PluginsNotLoaded { get; init; } = [];
}

/// <param name="Withheld">What was left out because it holds a path of this machine.</param>
public sealed record BuiltRecipe(
    Recipe Recipe, IReadOnlyList<RecipeAttachment> Attachments, IReadOnlyList<string> Withheld);

/// <summary>
/// Builds the recipe of the enabled mods of a profile. No absolute path and no folder of the machine
/// gets into it; the contents of the override files are not looked into.
/// </summary>
public static class RecipeBuilder
{
    private const string NoDefinition = "generic";

    public static BuiltRecipe Build(ExportProfile profile)
    {
        var privacy = new RecipePrivacy(
            profile.PrivateFolders.Append(profile.GameFolder)
                .Concat(profile.MountPoints.Select(mp => mp.Path)
                    .Where(p => RecipeMountPath.InGame(new MountPointDef("", "", p), profile.GameFolder) == null)));
        var withheld = new List<string>();
        var mountPoints = new List<RecipeMountPoint>();
        var positions = new Dictionary<MountPointDef, int>();

        int? PositionOf(string? id)
        {
            var mountPoint = profile.MountPoints.FirstOrDefault(
                                 mp => string.Equals(mp.Id, id, StringComparison.OrdinalIgnoreCase))
                             ?? profile.MountPoints.FirstOrDefault();
            if (mountPoint == null) return null;
            if (positions.TryGetValue(mountPoint, out var position)) return position;

            var path = RecipeMountPath.InGame(mountPoint, profile.GameFolder);
            mountPoints.Add(new RecipeMountPoint(
                Named(privacy.Clean(mountPoint.Name), "Mount point"), privacy.IsPrivate(path) ? null : path));
            return positions[mountPoint] = mountPoints.Count - 1;
        }

        var mods = profile.Mods.Where(m => m.Enabled).Select(mod =>
        {
            var name = Named(privacy.Clean(mod.Name), "Mod");
            return new RecipeMod
            {
                Name = name,
                Version = privacy.Clean(mod.Version),
                Groups = mod.Groups.Select(privacy.Clean).Where(g => !string.IsNullOrWhiteSpace(g)).ToList(),
                Pinned = mod.Pinned,
                MountPoint = PositionOf(mod.MountPointId),
                Packages = mod.Packages.Select(p => Public(p, name, privacy, withheld)).ToList(),
            };
        }).ToList();

        var attachments = Overrides(profile.Overrides, PositionOf, privacy, withheld);
        var definition = profile.Definition;

        var recipe = new Recipe
        {
            Game = new RecipeGame(
                string.IsNullOrWhiteSpace(definition) || definition == NoDefinition || privacy.IsPrivate(definition)
                    ? null : definition,
                Named(privacy.Clean(FileName(profile.ExecutablePath)), "game")),
            Mods = mods,
            MountPoints = mountPoints,
            PluginData = PluginData(profile, privacy, withheld),
        };
        return new BuiltRecipe(recipe, attachments, withheld);
    }

    private static RecipePackageEntry Public(
        RecipePackageEntry entry, string mod, RecipePrivacy privacy, List<string> withheld)
    {
        T? Kept<T>(T? value, bool isPrivate, string what) where T : class
        {
            if (value == null || !isPrivate) return value;
            withheld.Add($"{what} of '{mod}'");
            return null;
        }

        return new RecipePackageEntry
        {
            File = entry.File is { } file && privacy.Clean(FileName(file.Name)) is var name && name.Length > 0
                ? new RecipePackageFile(name, file.Size, Hash(file.Sha256, 64), Hash(file.Md5, 32))
                : null,
            Origin = Kept(entry.Origin,
                privacy.IsPrivate(entry.Origin?.Source) || privacy.IsPrivate(entry.Origin?.Reference), "the origin"),
            Result = Kept(entry.Result,
                entry.Result?.Any(m => privacy.IsPrivate(m.Source) || privacy.IsPrivate(m.Destination)) ?? false,
                "the list of files"),
            Contents = Kept(entry.Contents,
                entry.Contents?.Any(f => privacy.IsPrivate(f.Destination)) ?? false, "the list of files"),
            Choices = Kept(entry.Choices,
                entry.Choices is { } choices
                && (privacy.IsPrivate(choices.Installer) || privacy.IsPrivateData(choices.Data)),
                "the installer choices"),
            Page = entry.Page is { } page && !privacy.IsPrivate(page.Url)
                ? page with { Text = privacy.Clean(page.Text) }
                : null,
        };
    }

    private static IReadOnlyList<RecipeAttachment> Overrides(
        IReadOnlyList<ExportOverride> overrides, Func<string?, int?> positionOf, RecipePrivacy privacy,
        List<string> withheld)
    {
        var attachments = new List<RecipeAttachment>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in overrides)
        {
            var relative = file.Relative.Replace('\\', '/').TrimStart('/');
            if (privacy.IsPrivate(relative))
            {
                withheld.Add($"the override '{privacy.Clean(relative)}'");
                continue;
            }

            var entry = $"{RecipeArchive.OverridesFolder}{positionOf(file.MountPointId) ?? 0}/{relative}";
            if (taken.Add(entry)) attachments.Add(new RecipeAttachment(entry, file.Path));
            else withheld.Add($"the override '{relative}', whose name differs from another only in case");
        }
        return attachments;
    }

    private static Dictionary<string, IReadOnlyDictionary<string, string>> PluginData(
        ExportProfile profile, RecipePrivacy privacy, List<string> withheld)
    {
        string Lost(string plugin) => $"data of the plugin '{privacy.Clean(plugin)}'";

        withheld.AddRange(profile.PluginDataFailed.Select(Lost));
        withheld.AddRange(profile.PluginsNotLoaded.Select(p => $"{Lost(p)}, which is not loaded"));
        var kept = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        foreach (var (plugin, values) in profile.PluginData)
        {
            var clean = values
                .Where(v => !privacy.IsPrivate(plugin) && !privacy.IsPrivate(v.Key) && !privacy.IsPrivateData(v.Value))
                .ToDictionary(v => v.Key, v => v.Value);
            if (clean.Count < values.Count && !withheld.Contains(Lost(plugin))) withheld.Add(Lost(plugin));
            if (clean.Count > 0) kept[plugin] = clean;
        }
        return kept;
    }

    private static string FileName(string path) => path.Replace('\\', '/').TrimEnd('/').Split('/')[^1];

    private static string Named(string name, string otherwise) =>
        string.IsNullOrWhiteSpace(name) ? otherwise : name;

    private static string? Hash(string? hash, int length) =>
        hash?.Length == length && hash.All(char.IsAsciiHexDigit) ? hash : null;
}
