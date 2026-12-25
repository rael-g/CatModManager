using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>How much a recipe may ask of the machine that reads it.</summary>
/// <param name="MaxUnpackedBytes">Usually the free space where it goes.</param>
public sealed record RecipeLimits(long MaxUnpackedBytes)
{
    public int MaxEntries { get; init; } = 100_000;
    public long MaxJsonBytes { get; init; } = 32 << 20;

    /// <summary>Whether names have to be ones Windows takes.</summary>
    public bool WindowsNames { get; init; } = OperatingSystem.IsWindows();
}

/// <summary>What has to hold for a recipe to be read or written.</summary>
internal static class RecipeRules
{
    private const int MaxMods = 10_000;
    private const int MaxPackagesPerMod = 100;
    private const int MaxNameLength = 255;
    private const int MaxTextLength = 8192;
    private const int MaxNameBytes = 255;

    private static readonly HashSet<string> WindowsDevices = new(
        new[] { "CON", "PRN", "AUX", "NUL" }.Concat(
            Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })),
        StringComparer.OrdinalIgnoreCase);

    public static void Check(Recipe recipe, RecipeLimits limits)
    {
        Require(recipe.Format >= 1, "it has no format number");
        Require(recipe.Game is { Executable: not null } game
                && (game.Executable.Length == 0
                    ? IsText(game.NexusDomain, MaxNameLength)
                    : IsText(game.Executable, MaxNameLength) && game.Executable.IndexOfAny(['/', '\\']) < 0),
                "it does not say which game it is for");
        Require(recipe.Instructions == null || recipe.Instructions.Length <= MaxTextLength,
                "its instructions are too long");
        Require(recipe.Game!.Definition == null || IsText(recipe.Game.Definition, MaxNameLength),
                "its game definition is not valid");

        Require(recipe.MountPoints != null && recipe.MountPoints.Count <= MaxMods, "its mount points are missing");
        foreach (var mountPoint in recipe.MountPoints!)
        {
            Require(mountPoint != null && IsText(mountPoint.Name, MaxNameLength), "a mount point has no name");
            if (mountPoint!.Path is { } path) CheckPath(path, limits);
        }

        Require(recipe.Mods != null && recipe.Mods.Count <= MaxMods, "its list of mods is missing or too long");
        foreach (var mod in recipe.Mods!) CheckMod(mod, recipe.MountPoints.Count, limits);

        Require(recipe.PluginData != null, "its plugin data is not valid");
        foreach (var (plugin, values) in recipe.PluginData!)
            Require(IsText(plugin, MaxNameLength) && values != null
                    && values.All(v => IsText(v.Key, MaxNameLength) && v.Value != null), "its plugin data is not valid");

        Require(recipe.NotApplied != null && recipe.NotApplied.All(n =>
                    n != null && IsText(n.What, MaxTextLength) && n.Mods != null
                    && n.Mods.All(m => IsText(m, MaxNameLength))), "its list of what is not applied is not valid");
    }

    private static void CheckMod(RecipeMod mod, int mountPoints, RecipeLimits limits)
    {
        Require(mod != null && IsText(mod.Name, MaxNameLength), "a mod has no name");
        var name = mod!.Name;
        Require(mod.Version != null && mod.Version.Length <= MaxNameLength, $"'{name}' has no version field");
        Require(mod.Instructions == null || mod.Instructions.Length <= MaxTextLength,
                $"the instructions of '{name}' are too long");
        Require(mod.Groups != null && mod.Groups.All(g => IsText(g, MaxNameLength)), $"a group of '{name}' is not valid");
        Require(mod.MountPoint == null || (mod.MountPoint >= 0 && mod.MountPoint < mountPoints),
                $"'{name}' names a mount point the recipe does not have");
        Require(mod.Packages != null && mod.Packages.Count <= MaxPackagesPerMod && mod.Packages.All(p => p != null),
                $"the packages of '{name}' are not valid");

        foreach (var package in mod.Packages!)
        {
            if (package.File is { } file)
            {
                Require(IsText(file.Name, MaxNameLength) && file.Name.IndexOfAny(['/', '\\']) < 0
                        && file.Name is not ("." or ".."), $"a package of '{name}' has no file name");
                Require(file.Size is null or >= 0 && IsHex(file.Sha256, 64) && IsHex(file.Md5, 32),
                        $"the size or hash of '{file.Name}' is not valid");
            }

            if (package.Origin is { } origin)
                Require(IsText(origin.Source, MaxNameLength) && IsText(origin.Reference, MaxTextLength),
                        $"an origin of '{name}' is not valid");

            if (package.Choices is { } choices)
                Require(IsText(choices.Installer, MaxNameLength) && choices.Data != null,
                        $"the installer choices of '{name}' are not valid");

            foreach (var move in package.Result ?? []) CheckMove(move);

            Require(package.Result == null || package.Contents == null, $"'{name}' has two lists of files");
            foreach (var content in package.Contents ?? [])
            {
                Require(content != null && !string.IsNullOrEmpty(content.Destination) && content.Md5 != null
                        && IsHex(content.Md5, 32), $"a file of '{name}' has no destination or hash");
                CheckStays(content!.Destination);
            }

            if (package.LocalFile is { } local)
            {
                CheckPath(local, limits);
                Require(local.Replace('\\', '/').StartsWith(RecipeArchive.LocalFolder, StringComparison.Ordinal),
                        $"the local file of '{name}' is not under {RecipeArchive.LocalFolder}");
            }

            if (package.Page is { } page)
            {
                Require(page.Text != null && page.Text.Length <= MaxTextLength
                        && (page.Url != null || IsText(page.Text, MaxTextLength)),
                        $"the instructions of '{name}' are missing");
                Require(page.Url == null
                        || (Uri.TryCreate(page.Url, UriKind.Absolute, out var url)
                            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)),
                        $"the page of '{name}' is not a web address");
            }
        }
    }

    /// <summary>
    /// A move only has to stay in its folders. A name the system does not take costs its mod the
    /// result, not the whole recipe.
    /// </summary>
    private static void CheckMove(FileMove move)
    {
        Require(move.Source != null && move.Destination != null, "a file of a mod has no source or destination");
        CheckStays(move.Source!);
        CheckStays(move.Destination!);
    }

    /// <summary>Accepts a path only when it stays in the folder it is relative to, whatever the separator.</summary>
    private static void CheckStays(string path)
    {
        var portable = path.Replace('\\', '/');
        bool leaves = portable.StartsWith('/') || (portable.Length > 1 && portable[1] == ':')
                      || portable.Split('/').Contains("..");
        Require(!leaves, $"'{path}' leads outside the folder it belongs in");

        try { ModManagementService.Inside(Path.GetTempPath(), path.Replace('\0', '_')); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            throw new RecipeException($"This recipe cannot be used: '{path}' is not a path.", ex);
        }
    }

    /// <summary>Accepts a path that stays in its folder and that this system can write.</summary>
    public static void CheckPath(string path, RecipeLimits limits)
    {
        CheckStays(path);
        Require(Takes(path, limits.WindowsNames), $"'{path}' is a name this system does not accept");
    }

    public static bool Takes(string path, bool windows) =>
        path.Replace('\\', '/').Split('/').Where(s => s is not ("" or ".")).All(s => IsName(s, windows));

    private static bool IsName(string name, bool windows)
    {
        if (name.Contains('\0') || Encoding.UTF8.GetByteCount(name) > MaxNameBytes) return false;
        if (!windows) return true;

        return !name.Any(PortableFileName.IsRejected) && !name.EndsWith('.') && !name.EndsWith(' ')
               && !WindowsDevices.Contains(name.Split('.')[0]);
    }

    private static bool IsText(string? text, int max) => !string.IsNullOrWhiteSpace(text) && text.Length <= max;

    private static bool IsHex(string? hash, int length) =>
        hash == null || (hash.Length == length && hash.All(char.IsAsciiHexDigit));

    public static void Require(bool holds, string otherwise)
    {
        if (!holds) throw new RecipeException($"This recipe cannot be used: {otherwise}.");
    }
}
