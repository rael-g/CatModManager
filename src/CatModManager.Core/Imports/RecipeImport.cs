using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Plugins;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Imports;

/// <summary>Opens a file that says how to recreate a profile, so that it can be imported.</summary>
public sealed class RecipeImport(
    IGameService games, ImportTargets targets, Importer importer, IArchiveExtractor extractor,
    Func<IReadOnlyList<IRecipeReader>> readers, Func<IReadOnlyList<IDownloadSource>> sources,
    Func<IReadOnlyList<string>> plugins, string workRoot)
{
    public const string Extension = ".cmmrecipe";

    public Func<string, long> FreeSpace { get; set; } = folder => new DriveInfo(folder).AvailableFreeSpace;

    /// <summary>
    /// Whether the file may be a recipe, going by its name and what it lists. It is cheap, and says
    /// nothing of whether the file can be read.
    /// </summary>
    public bool MayBeRecipe(string path)
    {
        if (Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase)) return File.Exists(path);
        if (!File.Exists(path) || !extractor.CanOpen(path)) return false;

        var taking = readers();
        if (taking.Count == 0) return false;

        var entries = extractor.GetFileList(path).ToList();
        return taking.Any(r => r.MayRead(entries));
    }

    /// <returns>Null when the file is not a recipe of any kind known here.</returns>
    /// <exception cref="RecipeException">It is one and cannot be imported into this game.</exception>
    public async Task<OpenedRecipe?> OpenAsync(long gameId, string path, CancellationToken ct = default)
    {
        var game = await games.LoadGameAsync(gameId) ?? throw new RecipeException("The game is no longer there.");

        Directory.CreateDirectory(workRoot);
        var workspace = new TempWorkspace(workRoot);
        try
        {
            var opened = await Task.Run(() => ReadAsync(path, workspace.Path, ct), ct);
            if (opened is not { } read)
            {
                workspace.Dispose();
                return null;
            }

            var recipe = RenamedPlugins.Apply(read.Recipe);
            var target = await targets.ReadAsync(game, recipe, sources(), plugins(), ct);
            ImportPlan.For(recipe, target);
            return new OpenedRecipe(importer, workspace, game.Id, recipe, read.Files, target);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    private async Task<(Recipe Recipe, IReadOnlyList<RecipeAttachment> Files)?> ReadAsync(
        string path, string workspace, CancellationToken ct)
    {
        var limits = new RecipeLimits(FreeSpace(workspace));
        var folder = Path.Combine(workspace, "file");

        if (Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase))
        {
            var read = RecipeArchive.Read(path, limits);
            RecipeArchive.Extract(path, folder, limits);
            return (read.Recipe, read.Files
                .Select(name => new RecipeAttachment(name, Path.Combine(folder, name))).ToList());
        }

        if (!MayBeRecipe(path)) return null;
        if (extractor.UnpackedSize(path) > limits.MaxUnpackedBytes)
            throw new RecipeException("It unpacks to more than fits in the free space.");

        await extractor.ExtractAsync(path, folder, null, ct);
        var work = Directory.CreateDirectory(Path.Combine(workspace, "work")).FullName;
        return RecipeReaders.Read(readers(), folder, work, limits) is { } reading
            ? (reading.Recipe, reading.Files)
            : null;
    }
}

/// <summary>A recipe read and checked against a game. Nothing of the game has changed.</summary>
public sealed class OpenedRecipe : IDisposable
{
    private static readonly HashSet<string> Runnable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".so", ".dylib", ".bat", ".cmd", ".com", ".msi", ".ps1", ".sh", ".vbs", ".js",
        ".jar", ".asi", ".scr", ".py", ".desktop", ".appimage",
    };

    private readonly Importer _importer;
    private readonly IDisposable _workspace;
    private readonly ImportTarget _target;

    internal OpenedRecipe(Importer importer, IDisposable workspace, long gameId, Recipe recipe,
        IReadOnlyList<RecipeAttachment> files, ImportTarget target)
    {
        (_importer, _workspace, GameId, Recipe, Files, _target) = (importer, workspace, gameId, recipe, files, target);
    }

    public long GameId { get; }
    public Recipe Recipe { get; }
    public IReadOnlyList<RecipeAttachment> Files { get; }

    /// <summary>The override files, by their entry in the recipe.</summary>
    public IEnumerable<RecipeAttachment> Overrides =>
        Files.Where(f => f.Entry.Replace('\\', '/').StartsWith(RecipeArchive.OverridesFolder, StringComparison.Ordinal));

    /// <summary>The overrides that the system or the game would run.</summary>
    public IEnumerable<RecipeAttachment> RunnableOverrides() => Overrides.Where(IsRunnable);

    /// <param name="chosen">The optional mods the user ticked, by position in the recipe.</param>
    public ImportPlan Plan(IReadOnlySet<int>? chosen = null) => ImportPlan.For(Recipe, _target, chosen);

    /// <param name="folders">The folder of each mount point that needs one, by its position.</param>
    /// <returns>The id of the new profile.</returns>
    public Task<long> ImportAsync(string profileName, IReadOnlySet<int> chosen,
        IReadOnlyDictionary<int, string> folders) =>
        _importer.ImportAsync(new ConfirmedImport(GameId, Recipe, Plan(chosen), profileName)
        {
            Files = Files,
            Folders = folders,
        });

    public void Dispose() => _workspace.Dispose();

    private static bool IsRunnable(RecipeAttachment file)
    {
        if (Runnable.Contains(Path.GetExtension(file.Entry))) return true;

        Span<byte> head = stackalloc byte[4];
        using var content = File.OpenRead(file.Path);
        var read = content.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return read >= 2 && head is [(byte)'M', (byte)'Z', ..] or [(byte)'#', (byte)'!', ..]
               || read == 4 && head is [0x7F, (byte)'E', (byte)'L', (byte)'F'];
    }
}
