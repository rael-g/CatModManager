using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Imports;

/// <summary>
/// Carries out what is left of each import: asks the download list for what is missing, installs what
/// has arrived and puts it in its profile. It works from what is stored, so a pass after the
/// application was killed takes up where it was.
/// </summary>
public sealed class ImportRunner
{
    private const string NeedsAnswer = "Needs your answer to install.";

    private readonly ImportStore _store;
    private readonly DownloadService _downloads;
    private readonly IGameService _games;
    private readonly IModManagementService _mods;
    private readonly InstallDataRecorder _recorder;
    private readonly IProfileService _profiles;
    private readonly IArchiveExtractor _extractor;
    private readonly IImportHost _host;
    private readonly ILogService _log;
    private readonly SemaphoreSlim _turn = new(1, 1);

    public ImportRunner(ImportStore store, DownloadService downloads, IGameService games, IModManagementService mods,
        InstallDataRecorder recorder, IProfileService profiles, IArchiveExtractor extractor, IImportHost host,
        ILogService log)
    {
        (_store, _downloads, _games, _mods, _recorder, _profiles, _extractor, _host, _log) =
            (store, downloads, games, mods, recorder, profiles, extractor, host, log);

        downloads.WantedArrived += () => Last = Logged(AdvanceAsync());
        downloads.GivenUp += wants => Last = Logged(GiveUpAsync(wants));
        downloads.AnswerRequested += item => Last = Logged(AnswerAsync(item));
    }

    /// <summary>The pass the download list last asked for.</summary>
    internal Task Last { get; private set; } = Task.CompletedTask;

    /// <summary>Does everything that can be done without asking the user.</summary>
    public Task AdvanceAsync() => InTurnAsync(() => PassAsync([]));

    /// <summary>Installs what waits on the item, asking the user what its installer needs.</summary>
    public Task AnswerAsync(long itemId) => InTurnAsync(() => PassAsync(
        _downloads.Wanted.FirstOrDefault(w => w.Id == itemId)?.Wants ?? []));

    /// <summary>
    /// Takes the file the user chose for an item, keeping a copy with the downloads of the game.
    /// </summary>
    /// <returns>False when it is not the file that is waited for; the item says so.</returns>
    public async Task<bool> SupplyAsync(long itemId, string file)
    {
        if (_downloads.Wanted.FirstOrDefault(w => w.Id == itemId) is not { } item) return false;
        if (await _games.LoadGameAsync(item.GameId) is not { } game) return false;

        var expected = _store.LoadAll().SelectMany(i => i.Mods.SelectMany(m => m.Mod.Parts.Select((part, k) =>
                (Want: new ImportWant(i.Id, m.Position, k), part.Entry.File))))
            .Where(e => item.Wants.Any(e.Want.IsFor))
            .Select(e => e.File)
            .FirstOrDefault(f => f is { Sha256: not null } or { Md5: not null });
        var package = await _recorder.IdentifyAsync(file, CancellationToken.None);
        if (expected != null && !expected.SameAs(package.Sha256, package.Md5))
        {
            _downloads.Say(itemId, $"{Path.GetFileName(file)} is not the file of this mod.");
            return false;
        }

        Directory.CreateDirectory(game.DownloadsFolderPath);
        var kept = Path.GetFullPath(file);
        if (Path.GetDirectoryName(kept) != Path.GetFullPath(game.DownloadsFolderPath))
        {
            kept = Free(game.DownloadsFolderPath, Path.GetFileNameWithoutExtension(file), Path.GetExtension(file));
            File.Copy(file, kept);
        }

        _downloads.Supply(itemId, kept);
        return true;
    }

    /// <summary>Drops the mods these parts are of, with whatever was installed of them.</summary>
    public Task GiveUpAsync(IReadOnlyList<ImportWant> wants) => InTurnAsync(async () =>
    {
        var imports = _store.LoadAll().ToDictionary(i => i.Id);
        foreach (var (importId, position) in wants.Select(w => (w.ImportId, w.Mod)).Distinct())
        {
            if (!imports.TryGetValue(importId, out var import)) continue;
            if (import.Mods.FirstOrDefault(m => m.Position == position) is not { Done: false } mod) continue;

            if (mod.Folder is { } folder) await DeleteHalfAsync(import.GameId, folder);
            _store.Remove(importId, position);
            _downloads.Discard(w => w.ImportId == importId && w.Mod == position);
        }

        await PassAsync([]);
    });

    private async Task InTurnAsync(Func<Task> work)
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        try { await work().ConfigureAwait(false); }
        finally { _turn.Release(); }
    }

    private async Task Logged(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception ex) { _log.LogError("Could not go on with an import", ex); }
    }

    private async Task PassAsync(IReadOnlyList<ImportWant> mayAsk)
    {
        if (_downloads.RunsElsewhere) return;

        var imports = _store.LoadAll();
        var ids = imports.Select(i => i.Id).ToHashSet();
        _downloads.Discard(w => !ids.Contains(w.ImportId));

        foreach (var import in imports)
        {
            if (await _games.LoadGameAsync(import.GameId) is not { } game) continue;

            var mods = import.Mods.ToList();
            for (var i = 0; i < mods.Count; i++)
                if (!mods[i].Done) mods[i] = await ModAsync(import, game, mods, i, mayAsk);

            if (mods.All(m => m.Done))
            {
                _store.Delete(import.Id);
                _downloads.Discard(w => w.ImportId == import.Id);
            }
        }
    }

    private async Task<StoredImportMod> ModAsync(
        StoredImport import, Game game, IReadOnlyList<StoredImportMod> mods, int index,
        IReadOnlyList<ImportWant> mayAsk)
    {
        var mod = mods[index];
        if (mod.Folder == null) mod = await TakenFromTheGameAsync(import, game, mod);

        for (var k = 0; k < mod.Mod.Parts.Count; k++)
        {
            var part = mod.Mod.Parts[k];
            if (part.Installed) continue;

            var want = new ImportWant(import.Id, mod.Position, k, part.Entry.Page?.Url);
            var item = _downloads.Wanted.FirstOrDefault(w => w.Wants.Any(want.IsFor));
            var path = new[] { part.Path, item?.FilePath }.FirstOrDefault(p => p != null && File.Exists(p));

            if (path == null)
            {
                if (item == null || item.FilePath != null) Ask(game, mod.Mod, want, part.Entry);
                return mod;
            }

            mod = With(mod, k, part with { Path = path });
            _store.Save(import.Id, mod);

            var (installed, why) = (false, (string?)null);
            try
            {
                (mod, installed) = await InstallAsync(import, game, mod, k, path, mayAsk.Any(want.IsFor));
                if (!installed) why = NeedsAnswer;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError($"Could not install '{mod.Mod.Name}' of an import", ex);
                why = ex.Message;
            }

            item = _downloads.Wanted.FirstOrDefault(w => w.Wants.Any(want.IsFor));
            if (installed)
            {
                if (item != null) _downloads.Settle(item.Id, want);
                continue;
            }

            if (item == null)
            {
                Ask(game, mod.Mod, want, part.Entry, path, why);
            }
            else _downloads.Say(item.Id, why);
            return mod;
        }

        await PlaceAsync(import, mods, mod);
        mod = mod with { Done = true };
        _store.Save(import.Id, mod);
        return mod;
    }

    /// <summary>Another import may have installed the same mod since this one was planned.</summary>
    private async Task<StoredImportMod> TakenFromTheGameAsync(StoredImport import, Game game, StoredImportMod mod)
    {
        var had = new List<GameMod>();
        foreach (var each in _recorder.ModsOf(game.Id))
            had.Add(new GameMod(each.Id, each.Name, each.Version,
                RecipeInstallData.ToEntries(await _recorder.LoadAsync(game.Id, each.Folder)), each.Folder));

        var wanted = new RecipeMod
        {
            Name = mod.Mod.Name,
            Version = mod.Mod.Version,
            Packages = mod.Mod.Parts.Select(p => p.Entry).ToList(),
        };
        if (ImportPlan.SameAmong(wanted, had) is not { } same || !Directory.Exists(same.Folder)) return mod;

        foreach (var k in Enumerable.Range(0, mod.Mod.Parts.Count))
        {
            var want = new ImportWant(import.Id, mod.Position, k);
            if (_downloads.Wanted.FirstOrDefault(w => w.Wants.Any(want.IsFor)) is { } item)
                _downloads.Settle(item.Id, want);
        }

        mod = mod with
        {
            Folder = same.Folder,
            Mod = mod.Mod with
            {
                OfTheGame = true,
                Parts = mod.Mod.Parts.Select(p => p with { Installed = true }).ToList(),
            },
        };
        _store.Save(import.Id, mod);
        return mod;
    }

    private static StoredImportMod With(StoredImportMod mod, int k, ImportPart part)
    {
        var parts = mod.Mod.Parts.ToList();
        parts[k] = part;
        return mod with { Mod = mod.Mod with { Parts = parts } };
    }

    /// <summary>Puts an item on the download list for a part.</summary>
    private void Ask(Game game, ImportMod mod, ImportWant want, RecipePackageEntry entry,
        string? file = null, string? message = null)
    {
        var origin = entry.Origin;
        var request = origin != null && _downloads.Sources.Any(s => s.Id == origin.Source)
            ? new DownloadRequest(origin.Source, origin.Reference)
            : new DownloadRequest("", entry.File switch
            {
                { Sha256: { } sha256 } => "sha256:" + sha256.ToLowerInvariant(),
                { Md5: { } md5 } => "md5:" + md5.ToLowerInvariant(),
                _ => $"import:{want.ImportId}:{want.Mod}:{want.Part}",
            });

        var group = mod.Groups.FirstOrDefault();
        _downloads.Want(game.Id, request with
        {
            Name = mod.Name,
            Version = mod.Version.Length > 0 ? mod.Version : null,
            Group = group,
        }, want, message ?? (request.Source.Length == 0 ? Instructions(entry) : null), file);
    }

    private static string? Instructions(RecipePackageEntry entry) =>
        entry.Page is { Text.Length: > 0 } page ? page.Text
        : entry.File is { } file ? $"Choose the file {file.Name}." : "Choose the file of this mod.";

    private async Task<(StoredImportMod Mod, bool Installed)> InstallAsync(
        StoredImport import, Game game, StoredImportMod mod, int k, string path, bool mayAsk)
    {
        var entry = mod.Mod.Parts[k].Entry;
        var modsFolder = game.ModsFolderPath;
        Directory.CreateDirectory(modsFolder);
        var package = await _recorder.IdentifyAsync(path, CancellationToken.None);

        var expected = entry.File;
        var asExpected = expected is null or { Sha256: null, Md5: null }
                         || expected.SameAs(package.Sha256, package.Md5);

        using var workspace = new TempWorkspace(modsFolder);
        var source = path;
        var moves = asExpected ? entry.Result : null;
        var choices = entry.Choices;

        if (asExpected && moves == null && entry.Contents != null)
        {
            var extracted = Path.Combine(workspace.Path, "package");
            await _extractor.ExtractAsync(path, extracted, null, CancellationToken.None);
            moves = RecipeContents.Resolve(entry.Contents, extracted).Result;
            if (moves != null) source = extracted;
        }

        var recorded = moves != null;
        if (!recorded)
        {
            if (await _host.PlanAsync(game.Id, path, entry.Choices, mayAsk) is not { } plan) return (mod, false);
            (moves, choices) = (plan.Moves, plan.Choices);
        }

        var copied = new List<FileMove>();
        var mapping = new FileMapping(moves!);
        var folder = mod.Folder;

        if (k == 0 && (folder == null || !Directory.Exists(folder)))
        {
            var staged = await _mods.InstallModFromMappingAsync(
                source, mod.Mod.Name, Path.Combine(workspace.Path, "mod"), mapping, copied: copied);
            if (recorded) RequireAll(moves!, copied, path);

            folder ??= Free(modsFolder, Path.GetFileName(staged));
            mod = mod with { Folder = folder };
            _store.Save(import.Id, mod);
            Directory.Move(staged, folder);
        }
        else if (k > 0)
        {
            await _mods.InstallModFromMappingAsync(
                source, mod.Mod.Name, modsFolder, mapping, overrideTargetPath: folder, copied: copied);
            if (recorded) RequireAll(moves!, copied, path);
        }
        else copied.AddRange(mapping);

        var row = new Mod(mod.Mod.Name, folder!, 0, version: mod.Mod.Version);
        if ((await _recorder.LoadAsync(game.Id, folder!)).Count <= k)
            await _recorder.RecordAsync(game.Id, row, new InstallData
            {
                Package = package,
                Origin = entry.Origin,
                Result = copied,
                Choices = choices,
            }, join: k > 0);

        mod = With(mod, k, mod.Mod.Parts[k] with { Installed = true });
        _store.Save(import.Id, mod);
        return (mod, true);
    }

    private static void RequireAll(IReadOnlyList<FileMove> moves, IReadOnlyList<FileMove> copied, string package)
    {
        static string Plain(string path) => path.Replace('/', '\\').TrimStart('\\');

        var found = copied.Select(m => Plain(m.Source)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = moves.Select(m => Plain(m.Source)).FirstOrDefault(source => !found.Contains(source));
        if (missing != null)
            throw new InvalidDataException($"'{Path.GetFileName(package)}' does not hold '{missing}'.");
    }

    private static string Free(string folder, string name, string extension = "")
    {
        var path = Path.Combine(folder, name + extension);
        for (var number = 1; Path.Exists(path); number++)
            path = Path.Combine(folder, $"{name} ({number}){extension}");
        return path;
    }

    private async Task PlaceAsync(StoredImport import, IReadOnlyList<StoredImportMod> mods, StoredImportMod mod)
    {
        var earlier = mods.Where(m => m.Position < mod.Position && m.Done && m.Folder != null)
            .OrderByDescending(m => m.Position).Select(m => m.Folder!).ToList();

        await _host.EditProfileAsync(import.ProfileId,
            list => Place(list, mod.Mod, mod.Folder!, earlier));
    }

    /// <summary>After the nearest earlier mod of the import that the profile has on, or first.</summary>
    private static void Place(List<Mod> list, ImportMod wanted, string folder, IReadOnlyList<string> earlier)
    {
        static bool Is(Mod mod, string folder) =>
            string.Equals(mod.ModRootPath, folder, StringComparison.OrdinalIgnoreCase);

        var mine = list.FirstOrDefault(m => Is(m, folder))
                   ?? new Mod(wanted.Name, folder, 0, version: wanted.Version) { GameMountPointId = wanted.MountPointId };
        list.Remove(mine);

        var before = earlier.Select(f => list.FindIndex(m => Is(m, f) && m.IsEnabled)).FirstOrDefault(i => i >= 0, -1);
        var pinned = list.Count(m => m.IsPinned);
        mine.IsPinned = wanted.Pinned;
        list.Insert(wanted.Pinned ? Math.Min(before + 1, pinned) : Math.Max(before + 1, pinned), mine);

        mine.IsEnabled = true;
        mine.MountPointId = wanted.MountPointId;
        if (!wanted.OfTheGame && wanted.Groups.Count > 0) mine.SetGroups(wanted.Groups[0], wanted.Groups.Skip(1));
    }

    /// <summary>A mod some of whose packages never arrived is in no profile, and leaves the disk.</summary>
    private async Task DeleteHalfAsync(long gameId, string folder)
    {
        if (await _games.LoadGameAsync(gameId) is not { } game) return;
        if (!Path.GetFullPath(folder).StartsWith(
                Path.GetFullPath(game.ModsFolderPath) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return;

        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        await _profiles.UninstallModAsync(gameId, folder);
    }
}
