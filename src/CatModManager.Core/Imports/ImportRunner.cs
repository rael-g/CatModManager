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
    private const string NotTheFile = "This is not the file of the recipe.";
    private const string WaitsForTheRest = "Waits for the other packages of the mod.";

    private readonly ImportStore _store;
    private readonly DownloadService _downloads;
    private readonly IGameService _games;
    private readonly IModManagementService _mods;
    private readonly InstallDataRecorder _recorder;
    private readonly IProfileService _profiles;
    private readonly IOverwriteRegistry _overwrites;
    private readonly IArchiveExtractor _extractor;
    private readonly IImportHost _host;
    private readonly ILogService _log;
    private readonly SemaphoreSlim _turn = new(1, 1);

    public ImportRunner(ImportStore store, DownloadService downloads, IGameService games, IModManagementService mods,
        InstallDataRecorder recorder, IProfileService profiles, IOverwriteRegistry overwrites,
        IArchiveExtractor extractor, IImportHost host, ILogService log)
    {
        (_store, _downloads, _games, _mods, _recorder, _profiles, _overwrites, _extractor, _host, _log) =
            (store, downloads, games, mods, recorder, profiles, overwrites, extractor, host, log);

        downloads.WantedArrived += () => Last = Logged(AdvanceAsync());
        downloads.GivenUp += wants => Last = Logged(GiveUpAsync(wants));
        downloads.AnswerRequested += item => Last = Logged(AnswerAsync(item));
    }

    internal Func<string, long> FreeSpace { get; set; } = folder => new DriveInfo(folder).AvailableFreeSpace;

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

    /// <summary>Stops bringing the mods these parts are of. What the game has stays.</summary>
    public Task GiveUpAsync(IReadOnlyList<ImportWant> wants) => InTurnAsync(async () =>
    {
        foreach (var (importId, position) in wants.Select(w => (w.ImportId, w.Mod)).Distinct())
        {
            _store.Remove(importId, position);
            _downloads.Discard(w => w.ImportId == importId && w.Mod == position);
        }

        await PassAsync([]);
    });

    /// <summary>Runs with no pass of the imports going on at the same time.</summary>
    internal async Task InTurnAsync(Func<Task> work)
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

    /// <summary>The profile of an import was taken back, so the list of profiles changed.</summary>
    public event Action? ProfileRemoved;

    /// <summary>Takes back an import that was cut short while being prepared.</summary>
    internal async Task UndoAsync(StoredImport import)
    {
        foreach (var folder in import.Captures)
        {
            await _overwrites.ForgetAsync(import.GameId, folder);
            await _profiles.UninstallModAsync(import.GameId, folder);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        var used = _store.UsedMountPoints(import.GameId, import.ProfileId);
        var unused = import.MountPoints.Where(id => !used.Contains(id)).ToList();
        if (unused.Count > 0) await _host.RemoveMountPointsAsync(import.GameId, unused);

        // Last, since the import goes with it and takes what is needed to do this again.
        await _profiles.DeleteProfileAsync(import.ProfileId);
        ProfileRemoved?.Invoke();
    }

    private async Task PassAsync(IReadOnlyList<ImportWant> mayAsk)
    {
        if (_downloads.RunsElsewhere) return;

        var imports = new List<StoredImport>();
        foreach (var import in _store.LoadAll())
        {
            if (import.Preparing) await UndoAsync(import);
            else imports.Add(import);
        }

        var ids = imports.Select(i => i.Id).ToHashSet();
        _downloads.Discard(w => !ids.Contains(w.ImportId));

        var pass = new Pass(_downloads.Wanted);
        foreach (var import in imports)
        {
            if (await _games.LoadGameAsync(import.GameId) is not { } game) continue;

            var mods = import.Mods.ToList();
            for (var i = 0; i < mods.Count; i++)
                if (!mods[i].Done) mods[i] = await ModAsync(pass, import, game, mods, i, mayAsk);

            if (mods.All(m => m.Done))
            {
                _store.Delete(import.Id);
                _downloads.Discard(w => w.ImportId == import.Id);
            }
        }
    }

    /// <summary>What a pass reads once, however many mods it goes through.</summary>
    private sealed class Pass(IReadOnlyList<WantedItem> wanted)
    {
        private readonly Dictionary<(long, int, int), WantedItem> _items = wanted
            .SelectMany(item => item.Wants, (item, want) => (Key: (want.ImportId, want.Mod, want.Part), item))
            .GroupBy(pair => pair.Key)
            .ToDictionary(g => g.Key, g => g.First().item);

        /// <summary>The mods of each game, once one had to be looked for.</summary>
        public Dictionary<long, List<GameMod>> Mods { get; } = [];

        public WantedItem? Item(ImportWant want) => _items.GetValueOrDefault((want.ImportId, want.Mod, want.Part));
    }

    private async Task<List<GameMod>> ModsAsync(Pass pass, long gameId)
    {
        if (pass.Mods.TryGetValue(gameId, out var mods)) return mods;

        var data = await _recorder.LoadAllAsync(gameId);
        return pass.Mods[gameId] = _recorder.ModsOf(gameId)
            .Select(m => new GameMod(m.Id, m.Name, m.Version,
                RecipeInstallData.ToEntries(data.GetValueOrDefault(m.Folder) ?? []), m.Folder))
            .ToList();
    }

    private async Task<StoredImportMod> ModAsync(
        Pass pass, StoredImport import, Game game, IReadOnlyList<StoredImportMod> mods, int index,
        IReadOnlyList<ImportWant> mayAsk)
    {
        var mod = mods[index];
        if (mod.Folder == null) mod = await TakenFromTheGameAsync(pass, import, game, mods, mod);

        if (mod.Mod.OfTheGame)
        {
            if (Directory.Exists(mod.Folder)) await PlaceAsync(import, mods, mod);
            else _log.Log($"'{mod.Mod.Name}' left the game before the import could enable it.");
            return Finish(pass, import, mod);
        }

        var waiting = new Dictionary<int, string>();
        for (var k = 0; k < mod.Mod.Parts.Count; k++)
        {
            var part = mod.Mod.Parts[k];
            var want = Want(import, mod, k);
            var item = pass.Item(want);
            var path = new[] { part.Path, item?.FilePath }.FirstOrDefault(p => p != null && File.Exists(p));

            if (path == null)
            {
                if (item == null || item.FilePath != null) Ask(game, mod.Mod, want, part.Entry);
                waiting[k] = "";
                continue;
            }

            try
            {
                if (path != part.Path)
                {
                    var expected = part.Entry.File;
                    var package = await _recorder.IdentifyAsync(path, CancellationToken.None);
                    part = new ImportPart(part.Entry)
                    {
                        Path = path,
                        Differs = expected is { Sha256: not null } or { Md5: not null }
                                  && !expected.SameAs(package.Sha256, package.Md5),
                    };
                    mod = With(mod, k, part);
                    _store.Save(import.Id, mod);
                }

                if (part.Answer != null) continue;

                if (await AnswerForAsync(game, mod.Mod, part, mayAsk.Any(want.IsFor)) is { } answer)
                {
                    mod = With(mod, k, part with { Answer = answer });
                    _store.Save(import.Id, mod);
                }
                else waiting[k] = NeedsAnswer;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                waiting[k] = Failed(mod, ex);
            }
        }

        if (waiting.Count == 0)
        {
            var reached = 0;
            try
            {
                mod = await InstallAsync(pass, import, game, mod, k => reached = k);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                waiting[reached] = Failed(mod, ex);
            }
        }

        if (waiting.Count > 0)
        {
            Tell(pass, game, import, mod, waiting);
            return mod;
        }

        await PlaceAsync(import, mods, mod);
        return Finish(pass, import, mod);
    }

    private static ImportWant Want(StoredImport import, StoredImportMod mod, int k) =>
        new(import.Id, mod.Position, k, mod.Mod.Parts.ElementAtOrDefault(k)?.Entry.Page?.Url);

    private string Failed(StoredImportMod mod, Exception ex)
    {
        _log.LogError($"Could not install '{mod.Mod.Name}' of an import", ex);
        return ex.Message;
    }

    /// <summary>Says on the item of each package that is here why its mod is not yet in the game.</summary>
    private void Tell(Pass pass, Game game, StoredImport import, StoredImportMod mod, IReadOnlyDictionary<int, string> waiting)
    {
        for (var k = 0; k < mod.Mod.Parts.Count; k++)
        {
            var part = mod.Mod.Parts[k];
            if (part.Path == null || !File.Exists(part.Path)) continue;

            var want = Want(import, mod, k);
            var item = pass.Item(want);
            var why = waiting.GetValueOrDefault(k);
            if (item == null && why == null) continue;

            var message = Join(part.Differs ? NotTheFile : null, why ?? WaitsForTheRest);
            // A failed install is offered again, like a question.
            var hold = why == null ? ImportHold.OtherPackages : ImportHold.Answer;
            if (item == null) Ask(game, mod.Mod, want, part.Entry, part.Path, message, hold);
            else _downloads.Say(item.Id, message, hold);
        }
    }

    private static string? Join(params string?[] sentences)
    {
        var joined = string.Join(" ", sentences.Where(s => !string.IsNullOrEmpty(s)));
        return joined.Length == 0 ? null : joined;
    }

    private StoredImportMod Finish(Pass pass, StoredImport import, StoredImportMod mod)
    {
        for (var k = 0; k < mod.Mod.Parts.Count; k++)
        {
            var want = Want(import, mod, k);
            if (pass.Item(want) is not { } item) continue;

            var part = mod.Mod.Parts[k];
            _downloads.Settle(item.Id, want, Join(part.Differs ? NotTheFile : null, part.Answer?.Note));
        }

        mod = mod with { Done = true };
        _store.Save(import.Id, mod);
        return mod;
    }

    /// <summary>Another import may have installed the same mod since this one was planned.</summary>
    private async Task<StoredImportMod> TakenFromTheGameAsync(
        Pass pass, StoredImport import, Game game, IReadOnlyList<StoredImportMod> mods, StoredImportMod mod)
    {
        if (mod.Mod.OfTheGame) return mod;

        var mine = mods.Select(m => m.Folder).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var had = (await ModsAsync(pass, game.Id)).Where(m => !mine.Contains(m.Folder)).ToList();

        var wanted = new RecipeMod
        {
            Name = mod.Mod.Name,
            Version = mod.Mod.Version,
            Packages = mod.Mod.Parts.Select(p => p.Entry).ToList(),
        };
        if (ImportPlan.SameAmong(wanted, had) is not { } same || !Directory.Exists(same.Folder)) return mod;

        foreach (var k in Enumerable.Range(0, mod.Mod.Parts.Count))
        {
            var want = Want(import, mod, k);
            if (pass.Item(want) is { } item) _downloads.Settle(item.Id, want);
        }

        mod = mod with { Folder = same.Folder, Mod = mod.Mod with { OfTheGame = true, Parts = [] } };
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
        string? file = null, string? message = null, ImportHold hold = ImportHold.None)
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
        }, want, message ?? (request.Source.Length == 0 ? Instructions(entry) : null), file, hold);
    }

    private static string? Instructions(RecipePackageEntry entry) =>
        entry.Page is { Text.Length: > 0 } page ? page.Text
        : entry.File is { } file ? $"Choose the file {file.Name}." : "Choose the file of this mod.";

    /// <returns>Null when the installer of the package has to ask and may not, or the user gave up.</returns>
    private async Task<ImportAnswer?> AnswerForAsync(Game game, ImportMod mod, ImportPart part, bool mayAsk)
    {
        var entry = part.Entry;
        if (!part.Differs && entry.Result != null) return new ImportAnswer(entry.Result, entry.Choices, true);

        if (!part.Differs && entry.Contents != null)
        {
            Directory.CreateDirectory(game.ModsFolderPath);
            RequireSpace(game.ModsFolderPath, [part.Path!]);
            using var workspace = new TempWorkspace(game.ModsFolderPath);
            await _extractor.ExtractAsync(part.Path!, workspace.Path, null, CancellationToken.None);
            if (RecipeContents.Resolve(entry.Contents, workspace.Path).Result is { } found)
                return new ImportAnswer(found, entry.Choices, true);
        }

        var plan = await _host.PlanAsync(new PlanRequest(game.Id, part.Path!, mod.Name)
        {
            MountPointId = mod.MountPointId,
            Choices = entry.Choices,
            MayAsk = mayAsk,
        });
        return plan == null ? null : new ImportAnswer(plan.Moves, plan.Choices, false) { Note = plan.Note };
    }

    /// <summary>
    /// Puts all the packages together aside, and moves the folder into the game once every one of
    /// them is in it.
    /// </summary>
    private async Task<StoredImportMod> InstallAsync(
        Pass pass, StoredImport import, Game game, StoredImportMod mod, Action<int> reached)
    {
        Directory.CreateDirectory(game.ModsFolderPath);

        var packages = new List<InstallPackage>();
        foreach (var part in mod.Mod.Parts)
            packages.Add(await _recorder.IdentifyAsync(part.Path!, CancellationToken.None));

        if (mod.Folder == null || !Directory.Exists(mod.Folder) || !await IsOursAsync(game, mod.Folder, packages))
        {
            RequireSpace(game.ModsFolderPath, mod.Mod.Parts.Select(p => p.Path!));
            using var workspace = new TempWorkspace(game.ModsFolderPath);
            string? staged = null;
            for (var k = 0; k < mod.Mod.Parts.Count; k++)
            {
                reached(k);
                var part = mod.Mod.Parts[k];
                var copied = new List<FileMove>();
                staged = await _mods.InstallModFromMappingAsync(part.Path!, mod.Mod.Name,
                    Path.Combine(workspace.Path, "mod"), new FileMapping(part.Answer!.Moves),
                    overrideTargetPath: staged, copied: copied, over: Joining(mod, k));
                if (part.Answer.Recorded) RequireAll(part.Answer.Moves, copied, part.Path!);
                mod = With(mod, k, part with { Copied = copied });
            }

            var folder = Free(game.ModsFolderPath, Path.GetFileName(staged!));
            mod = mod with { Folder = folder };
            _store.Save(import.Id, mod);
            Directory.Move(staged!, folder);
        }

        var row = new Mod(mod.Mod.Name, mod.Folder!, 0, version: mod.Mod.Version);
        var recorded = (await _recorder.LoadAsync(game.Id, mod.Folder!)).Count;
        for (var k = recorded; k < mod.Mod.Parts.Count; k++)
        {
            var part = mod.Mod.Parts[k];
            await _recorder.RecordAsync(game.Id, row, new InstallData
            {
                Package = packages[k],
                Origin = part.Entry.Origin,
                Result = part.Copied,
                Choices = part.Answer!.Choices,
            }, join: k > 0);
        }

        if (pass.Mods.TryGetValue(game.Id, out var had))
        {
            var data = await _recorder.LoadAsync(game.Id, mod.Folder!);
            had.Add(new GameMod(-had.Count - 1, mod.Mod.Name, mod.Mod.Version,
                RecipeInstallData.ToEntries(data), mod.Folder!));
        }

        return mod;
    }

    /// <summary>
    /// A recorded result is spelled as the export found it. What an installer planned takes the
    /// spelling that is there, as a package joined by hand does.
    /// </summary>
    private static OverMod? Joining(StoredImportMod mod, int k)
    {
        var part = mod.Mod.Parts[k];
        if (k == 0 || part.Answer!.Recorded) return null;

        var before = mod.Mod.Parts.Take(k).Select(p => new InstallData { Result = p.Copied }).ToList();
        return new OverMod(mod.Mod.Name, before, Update: false, Path.GetFileName(part.Path!));
    }

    /// <summary>
    /// A folder stored before a kill may since have been taken by another mod, which the install data
    /// of another package tells.
    /// </summary>
    private async Task<bool> IsOursAsync(Game game, string folder, IReadOnlyList<InstallPackage> packages)
    {
        var data = await _recorder.LoadAsync(game.Id, folder);
        return data.Count <= packages.Count
               && data.Select((one, k) => one.Package?.Sha256 == packages[k].Sha256).All(same => same);
    }

    /// <summary>Each package is extracted aside before it is copied, so the largest counts twice.</summary>
    private void RequireSpace(string folder, IEnumerable<string> packages)
    {
        var sizes = packages.Select(p => File.Exists(p) ? _extractor.UnpackedSize(p) ?? 0 : 0).ToList();
        var needed = sizes.Sum() + sizes.DefaultIfEmpty().Max();
        if (needed > FreeSpace(folder))
            throw new IOException($"Not enough free space to unpack it: {FileSize.Text(needed)} are needed.");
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

        await _host.EditProfileAsync(import.GameId, import.ProfileId,
            list => Place(list, mod.Mod, mod.Folder!, earlier));
    }

    /// <summary>After the nearest earlier mod of the import that the profile has on, or first.</summary>
    private static Mod Place(List<Mod> list, ImportMod wanted, string folder, IReadOnlyList<string> earlier)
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
        return mine;
    }
}
