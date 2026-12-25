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
using CatModManager.Core.Services.Downloads;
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
    ImportStore store, ImportRunner runner, DownloadService downloads, IImportHost host, ILogService log)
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

        if (downloads.RunsElsewhere)
            throw new RecipeException("Another window of CMM has the downloads. Import there.");

        var name = "";
        long profileId = 0;
        await runner.InTurnAsync(async () =>
        {
            name = await FreeNameAsync(game.Id, import.ProfileName);
            (var id, profileId) = store.Prepare(game.Id, name);
            var captures = new List<string>();
            var addedIds = new List<string>();
            try
            {
                var (mountPoints, added) = MountPoints(game, import);
                if (added.Count > 0)
                {
                    addedIds.AddRange(added.Select(mp => mp.Id));
                    store.SetMountPoints(id, addedIds);
                    await host.AddMountPointsAsync(game.Id, added);
                }
                var local = CopyPackages(game.DownloadsFolderPath, import);
                SetPluginData(profileId, import.Recipe);
                await AddOverridesAsync(game, new Profile { Id = profileId, Name = name, GameId = game.Id },
                    import, mountPoints, id, captures);
                store.Ready(id, Mods(plan, mountPoints, local));
            }
            catch
            {
                try
                {
                    await runner.UndoAsync(new StoredImport(id, game.Id, profileId, []) 
                    {
                        Captures = captures, MountPoints = addedIds,
                    });
                }
                catch (Exception ex) { log.LogError($"The import into '{name}' will be undone later", ex); }
                throw;
            }
        });

        try { await runner.AdvanceAsync(); }
        catch (Exception ex) { log.LogError($"The import into '{name}' will go on later", ex); }
        return profileId;
    }

    /// <summary>The id each mount point of the recipe will have in the game, and those it lacks.</summary>
    private static (List<string> Ids, List<MountPointDef> Added) MountPoints(Game game, ConfirmedImport import)
    {
        var ids = new List<string>();
        var added = new List<MountPointDef>();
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
            added.Add(new MountPointDef(id, name, chosen ?? planned.MountPoint.Path ?? ""));
            ids.Add(id);
        }
        return (ids, added);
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
                target = Path.Combine(downloads, SafeFileName.Numbered(name, number));

            if (!File.Exists(target)) File.Copy(files[entry], target);
            copied[entry] = target;
        }
        return copied;
    }

    private static string SafeName(string name) => SafeFileName.From(name);

    private static bool SameContent(string one, string other)
    {
        using var first = File.OpenRead(one);
        using var second = File.OpenRead(other);
        return first.Length == second.Length
               && System.Security.Cryptography.SHA256.HashData(first)
                   .SequenceEqual(System.Security.Cryptography.SHA256.HashData(second));
    }

    private static List<StoredImportMod> Mods(
        ImportPlan plan, IReadOnlyList<string> mountPoints, IReadOnlyDictionary<string, string> local)
    {
        var mods = new List<StoredImportMod>();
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
                OfTheGame = planned.Action == ModAction.Enable,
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
            mods.Add(new StoredImportMod(i, imported, planned.ExistingFolder));
        }
        return mods;
    }

    private void SetPluginData(long profileId, Recipe recipe)
    {
        foreach (var (plugin, values) in recipe.PluginData)
        {
            foreach (var (key, value) in values)
            {
                try
                {
                    if (JsonNode.Parse(value) is { } node)
                        pluginData.Store(profileId, plugin, key, node.ToJsonString());
                }
                catch (JsonException ex)
                {
                    log.LogError($"The recipe's data '{key}' of the plugin '{plugin}' is not JSON", ex);
                }
            }
        }
    }

    private async Task AddOverridesAsync(Game game, Profile profile, ConfirmedImport import,
        IReadOnlyList<string> mountPoints, long importId, List<string> captures)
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

            captures.Add(folder);
            store.SetCaptures(importId, captures);
            Directory.CreateDirectory(folder);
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
