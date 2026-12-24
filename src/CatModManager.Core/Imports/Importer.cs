using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Imports;

/// <summary>An import the user confirmed.</summary>
public sealed record ConfirmedImport(long GameId, Recipe Recipe, ImportPlan Plan, string ProfileName)
{
    /// <summary>The files of the recipe, by their entry.</summary>
    public IReadOnlyList<RecipeAttachment> Files { get; init; } = [];

    /// <summary>The folder chosen for each mount point the plan could not place, by its position.</summary>
    public IReadOnlyDictionary<int, string> Folders { get; init; } = new Dictionary<int, string>();
}

/// <summary>Creates the profile of a confirmed import and starts carrying it out.</summary>
public sealed class Importer(
    IGameService games, IProfileService profiles, IPluginDataStore pluginData, IOverwriteRegistry overwrites,
    ImportStore store, ImportRunner runner, ILogService log)
{
    /// <returns>The id of the new profile. No other profile changes.</returns>
    /// <exception cref="RecipeException">Something the import needs is not set; nothing was created.</exception>
    public async Task<long> ImportAsync(ConfirmedImport import)
    {
        var (recipe, plan) = (import.Recipe, import.Plan);
        var game = await games.LoadGameAsync(import.GameId)
                   ?? throw new RecipeException("The game is no longer there.");
        if (string.IsNullOrWhiteSpace(game.ModsFolderPath) || string.IsNullOrWhiteSpace(game.DownloadsFolderPath))
            throw new RecipeException("Set the mods and downloads folders of the game first.");
        if (plan.MountPoints.Select((p, i) => (p, i)).Any(x =>
                x.p.Action == MountPointAction.ChooseFolder && !import.Folders.ContainsKey(x.i)))
            throw new RecipeException("Choose a folder for every mount point outside the game.");

        var mountPoints = AddMountPoints(game, import);
        await games.SaveGameAsync(game);
        var local = CopyPackages(game.DownloadsFolderPath, import);

        var profile = new Profile { Name = await FreeNameAsync(game.Id, import.ProfileName), GameId = game.Id };
        await profiles.SaveProfileAsync(profile);
        var captures = new List<string>();
        try
        {
            var mods = Mods(plan, mountPoints, local);
            await EnableWhatTheGameHasAsync(profile.Id, mods);
            SetPluginData(profile.Id, recipe);
            await AddOverridesAsync(game, profile, import, mountPoints, captures);
            store.Create(game.Id, profile.Id, mods.Select(m => m.Row).ToList());
        }
        catch
        {
            await profiles.DeleteProfileAsync(profile.Id);
            foreach (var folder in captures)
            {
                await overwrites.ForgetAsync(game.Id, folder);
                await profiles.UninstallModAsync(game.Id, folder);
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            throw;
        }

        try { await runner.AdvanceAsync(); }
        catch (Exception ex) { log.LogError($"The import into '{profile.Name}' will go on later", ex); }
        return profile.Id;
    }

    /// <summary>The id each mount point of the recipe has in the game, adding those it lacks.</summary>
    private static List<string> AddMountPoints(Game game, ConfirmedImport import)
    {
        var ids = new List<string>();
        var names = game.UserMountPoints.Select(mp => mp.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < import.Plan.MountPoints.Count; i++)
        {
            var planned = import.Plan.MountPoints[i];
            var chosen = import.Folders.GetValueOrDefault(i);
            if (planned.Id is { } had && (chosen == null || SameFolder(chosen, planned.Folder)))
            {
                ids.Add(had);
                continue;
            }

            var name = planned.MountPoint.Name;
            for (var number = 2; !names.Add(name); number++) name = $"{planned.MountPoint.Name} ({number})";

            var id = "import-" + Guid.NewGuid().ToString("N")[..8];
            game.UserMountPoints.Add(new MountPointDef(id, name, chosen ?? planned.MountPoint.Path ?? ""));
            ids.Add(id);
        }
        return ids;
    }

    private static bool SameFolder(string one, string? other) =>
        other != null && string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(one)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(other)), StringComparison.Ordinal);

    /// <summary>Copies the packages that come with the recipe to the downloads folder, by entry.</summary>
    private static Dictionary<string, string> CopyPackages(string downloads, ConfirmedImport import)
    {
        var files = import.Files.ToDictionary(f => f.Entry.Replace('\\', '/'), f => f.Path, StringComparer.Ordinal);
        var copied = new Dictionary<string, string>(StringComparer.Ordinal);
        Directory.CreateDirectory(downloads);

        foreach (var package in import.Plan.Mods.SelectMany(m => m.Packages)
                     .Where(p => p.Source == PackageSource.Recipe))
        {
            var entry = package.Path!.Replace('\\', '/');
            if (copied.ContainsKey(entry)) continue;

            var name = SafeName(package.Entry.File?.Name ?? entry.Split('/')[^1]);
            var target = Path.Combine(downloads, name);
            for (var number = 2; File.Exists(target) && !SameContent(target, files[entry]); number++)
                target = Path.Combine(downloads, Services.Downloads.SafeFileName.Numbered(name, number));

            if (!File.Exists(target)) File.Copy(files[entry], target);
            copied[entry] = target;
        }
        return copied;
    }

    private static string SafeName(string name) => Services.Downloads.SafeFileName.From(name);

    private static bool SameContent(string one, string other)
    {
        using var first = File.OpenRead(one);
        using var second = File.OpenRead(other);
        return first.Length == second.Length
               && System.Security.Cryptography.SHA256.HashData(first)
                   .SequenceEqual(System.Security.Cryptography.SHA256.HashData(second));
    }

    private sealed record Planned(StoredImportMod Row, string? Existing);

    private static List<Planned> Mods(
        ImportPlan plan, IReadOnlyList<string> mountPoints, IReadOnlyDictionary<string, string> local)
    {
        var mods = new List<Planned>();
        for (var i = 0; i < plan.Mods.Count; i++)
        {
            var planned = plan.Mods[i];
            if (planned.Action == ModAction.LeaveOut) continue;

            var mod = planned.Mod;
            var imported = new ImportMod
            {
                Name = planned.Name,
                Version = mod.Version,
                Groups = mod.Groups,
                Pinned = mod.Pinned,
                MountPointId = mod.MountPoint is { } at ? mountPoints[at] : null,
                Parts = planned.Packages.Select(p => new ImportPart(p.Entry)
                {
                    Path = p.Source switch
                    {
                        PackageSource.DownloadsFolder => p.Path,
                        PackageSource.Recipe => local[p.Path!.Replace('\\', '/')],
                        _ => null,
                    },
                }).ToList(),
            };
            mods.Add(new Planned(new StoredImportMod(i, imported), planned.ExistingFolder));
        }
        return mods;
    }

    /// <summary>Puts the mods the game has on top of the list, in the order of the recipe.</summary>
    private async Task EnableWhatTheGameHasAsync(long profileId, List<Planned> mods)
    {
        var profile = await profiles.LoadProfileAsync(profileId) ?? throw new RecipeException("The profile is gone.");

        var enabled = new List<Mod>();
        for (var i = 0; i < mods.Count; i++)
        {
            var (row, existing) = mods[i];
            if (existing == null) continue;

            var mod = profile.Mods.FirstOrDefault(m =>
                          string.Equals(m.ModRootPath, existing, StringComparison.OrdinalIgnoreCase))
                      ?? throw new RecipeException($"'{row.Mod.Name}' is no longer in the game. Import again.");

            mod.IsEnabled = true;
            mod.IsPinned = row.Mod.Pinned;
            mod.MountPointId = row.Mod.MountPointId;
            if (row.Mod.Groups.Count > 0) mod.SetGroups(row.Mod.Groups[0], row.Mod.Groups.Skip(1));
            enabled.Add(mod);
            mods[i] = new Planned(row with { Folder = mod.ModRootPath, Done = true }, existing);
        }

        var ordered = enabled.OrderByDescending(m => m.IsPinned)
            .Concat(profile.Mods.Except(enabled)).ToList();
        for (var i = 0; i < ordered.Count; i++) ordered[i].Priority = ordered.Count - 1 - i;
        profile.Mods = ordered;
        await profiles.SaveProfileAsync(profile);
    }

    private void SetPluginData(long profileId, Recipe recipe)
    {
        foreach (var (plugin, values) in recipe.PluginData)
        {
            var data = pluginData.For(plugin);
            foreach (var (key, value) in values)
            {
                try
                {
                    if (JsonNode.Parse(value) is { } node) data.Set(profileId, key, node);
                }
                catch (JsonException ex)
                {
                    log.LogError($"The recipe's data '{key}' of the plugin '{plugin}' is not JSON", ex);
                }
            }
        }
    }

    private async Task AddOverridesAsync(Game game, Profile profile, ConfirmedImport import,
        IReadOnlyList<string> mountPoints, List<string> captures)
    {
        var overrides = import.Files
            .Select(f => (Parts: f.Entry.Replace('\\', '/').Split('/', 3), f.Path))
            .Where(f => f.Parts is ["files", _, _]
                        && int.TryParse(f.Parts[1], out var at) && at >= 0 && at < mountPoints.Count)
            .GroupBy(f => mountPoints[int.Parse(f.Parts[1])]);

        foreach (var group in overrides)
        {
            var name = SafeName($"{profile.Name} overrides");
            var folder = Path.Combine(game.ModsFolderPath, name);
            for (var number = 2; Path.Exists(folder); number++)
                folder = Path.Combine(game.ModsFolderPath, $"{name} ({number})");

            Directory.CreateDirectory(folder);
            captures.Add(folder);
            foreach (var (parts, path) in group)
            {
                var target = ModManagementService.Inside(folder, parts[2]);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(path, target, overwrite: true);
            }

            await overwrites.RegisterAsync(game.Id, folder, group.Key, profile.Id);
            await profiles.AddCaptureFolderAsync(profile.Id, folder, group.Key);
        }
    }

    private async Task<string> FreeNameAsync(long gameId, string wanted)
    {
        var taken = (await profiles.ListProfilesAsync(gameId)).Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = string.IsNullOrWhiteSpace(wanted) ? "Imported" : wanted.Trim();
        var free = name;
        for (var number = 2; taken.Contains(free); number++) free = $"{name} ({number})";
        return free;
    }
}
