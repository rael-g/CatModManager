using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>Reads what a game has, to plan the import of a recipe into it.</summary>
public sealed class ImportTargets(
    IInstallDataStore installData, PackageHasher packages, IGameSupportService supports)
{
    /// <param name="sources">The download sources installed.</param>
    /// <param name="plugins">The ids of the plugins installed.</param>
    public async Task<ImportTarget> ReadAsync(Game game, Recipe recipe,
        IReadOnlyList<IDownloadSource> sources, IReadOnlyCollection<string> plugins, CancellationToken ct = default)
    {
        var support = supports.GetSupportById(game.GameSupportId);

        var data = await installData.LoadAllAsync(game.Id);
        var mods = installData.ModsOf(game.Id)
            .Select(mod => new GameMod(mod.Id, mod.Name, mod.Version,
                RecipeInstallData.ToEntries(data.GetValueOrDefault(mod.Folder) ?? []), mod.Folder))
            .ToList();

        return new ImportTarget
        {
            Definition = support.GameId,
            ExecutablePath = game.GameExecutablePath,
            GameFolder = game.BaseDataPath,
            NexusDomain = support.NexusDomain,
            ListIsForIt = recipe.Game.NexusDomain is { } domain
                ? sources.Select(s => s.IsListFor(domain, new ManagedGame(
                        game.Id, game.DisplayName, false, support.NexusDomain, support.GameId)))
                    .FirstOrDefault(answer => answer != null)
                : null,
            MountPoints = MountPointDef.Effective(support.GameDefinedMountPoints, game.UserMountPoints),
            Mods = mods,
            Downloads = await DownloadsAsync(game.DownloadsFolderPath, recipe, ct),
            Sources = sources.Select(s => s.Id).ToList(),
            Plugins = plugins,
        };
    }

    /// <summary>Only the files that may be a package of the recipe are read, going by their size.</summary>
    private async Task<IReadOnlyList<DownloadedFile>> DownloadsAsync(string folder, Recipe recipe, CancellationToken ct)
    {
        var wanted = recipe.Mods.SelectMany(m => m.Packages).Select(p => p.File)
            .OfType<RecipePackageFile>().Where(f => f.Sha256 != null || f.Md5 != null).ToList();
        if (wanted.Count == 0 || !Directory.Exists(folder)) return [];

        var anySize = wanted.Any(f => f.Size == null);
        var sizes = wanted.Select(f => f.Size ?? -1).ToHashSet();

        var files = new List<DownloadedFile>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (file.Extension.Equals(".part", StringComparison.OrdinalIgnoreCase)) continue;
            if (!anySize && !sizes.Contains(file.Length)) continue;

            var package = await packages.IdentifyAsync(file.FullName, ct);
            files.Add(new DownloadedFile(file.FullName, package.Sha256, package.Md5));
        }
        return files;
    }
}
