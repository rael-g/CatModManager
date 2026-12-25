using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services.Downloads;

/// <summary>Owns the downloads of every game: the list, the queue, the files and the install.</summary>
public sealed class DownloadService : IDownloads
{
    private const int TransfersAtOnce = 3;
    private const string RunningElsewhere = "The downloads run in the CatModManager that is already open.";
    private static readonly TimeSpan TakeOverEvery = TimeSpan.FromSeconds(2);

    private readonly IDownloadStore _store;
    private readonly IDownloadLock _ownership;
    private readonly IGameService _games;
    private readonly IGameSupportService _supports;
    private readonly IReadOnlyList<IDownloadSource> _sources;
    private readonly IDownloadHost _host;
    private readonly ILogService _log;
    private readonly IClock _clock;
    private readonly FileTransfer _transfer;
    private readonly PackageHasher? _packages;

    private readonly object _lock = new();
    private readonly List<Entry> _entries = [];
    private readonly TaskCompletionSource _owned = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _closing = new();
    private readonly HashSet<string> _resolving = new(StringComparer.Ordinal);
    private readonly TransferSlots _slots = new(TransfersAtOnce);
    private readonly EventRelay _events;
    private readonly TaskCompletionSource _gamesLoaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _intake = Task.CompletedTask;
    private TaskCompletionSource? _idle;
    private int _working;
    private bool _paused;
    private bool _closed;

    /// <param name="sources">Read on every use, so sources registered later are seen.</param>
    public DownloadService(IDownloadStore store, IDownloadLock ownership, IGameService games, IGameSupportService supports,
        IReadOnlyList<IDownloadSource> sources, IDownloadHost host, ILogService log, IClock clock,
        FileTransfer transfer, PackageHasher? packages = null)
    {
        _store = store;
        _ownership = ownership;
        _games = games;
        _supports = supports;
        _sources = sources;
        _host = host;
        _log = log;
        _clock = clock;
        _transfer = transfer;
        _packages = packages;
        _events = new EventRelay(log);

        if (ownership.TryTake()) TakeOver();
        else _ = TakeOverWhenFreeAsync();
    }

    /// <summary>Raised on whichever thread made the change.</summary>
    public event Action<DownloadItem>? Changed;

    /// <inheritdoc cref="Changed"/>
    public event Action<DownloadItem>? Completed;

    /// <summary>A file some import waits for is complete.</summary>
    public event Action? WantedArrived;

    /// <summary>The user removed an item, and so gave up on what waited for it.</summary>
    public event Action<IReadOnlyList<ImportWant>>? GivenUp;

    /// <summary>The user asked to install a file an import waits on an answer for.</summary>
    public event Action<long>? AnswerRequested;

    /// <summary>Takes the file the user chose for an item an import waits on.</summary>
    public Func<long, string, Task<bool>>? Supplier { get; set; }

    public Task<bool> SupplyAsync(long itemId, string file) =>
        Supplier?.Invoke(itemId, file) ?? Task.FromResult(false);

    public IReadOnlyList<WantedItem> Wanted
    {
        get
        {
            lock (_lock)
                return Current().Where(e => e.Record.Wants.Count > 0).Select(e => new WantedItem(
                    e.Record.Id, e.Record.GameId, e.Record.State,
                    e.Record.State == DownloadState.Completed ? e.Record.FilePath : null,
                    e.Record.Wants.ToList())).ToList();
        }
    }

    /// <summary>
    /// Has the list get a file for an import, on the item of that file when there is one. Without a
    /// source the item waits for the user to give the file.
    /// </summary>
    /// <param name="file">The file, when it is already on disk.</param>
    public void Want(long gameId, DownloadRequest request, ImportWant want,
        string? message = null, string? file = null)
    {
        if (!Owns()) return;

        lock (_lock)
        {
            if (_closed) return;

            var entry = Find(gameId, request.Source, request.Reference);
            var added = entry == null;
            entry ??= Append(gameId, request);

            entry.Record.Wants.RemoveAll(want.IsFor);
            entry.Record.Wants.Add(want);

            var here = entry.Record.State == DownloadState.Completed && File.Exists(entry.Record.FilePath);
            if (file != null)
            {
                Complete(entry, file);
                entry.Record.Message = message;
            }
            else if (!here && (added || entry.Ended))
            {
                Requeue(entry);
                if (request.Source.Length == 0) entry.Record.Message = message;
            }

            Publish(entry);
            if (entry.Record.State == DownloadState.Completed) _events.Add(() => WantedArrived?.Invoke());
        }

        Pump();
    }

    /// <summary>What waited for this item has it.</summary>
    public void Settle(long itemId, ImportWant want, string? note = null)
    {
        lock (_lock)
        {
            if (ById(itemId) is not { } entry || entry.Record.Wants.RemoveAll(want.IsFor) == 0) return;

            if (entry.Record.Wants.Count == 0) entry.Record.Message = note;
            Publish(entry);
        }

        _events.Run();
    }

    public void Say(long itemId, string? message)
    {
        lock (_lock)
        {
            if (ById(itemId) is not { } entry || entry.Record.Message == message) return;
            entry.Record.Message = message;
            Publish(entry);
        }

        _events.Run();
    }

    /// <summary>The user found the file of an item.</summary>
    public void Supply(long itemId, string path)
    {
        if (!Owns()) return;

        lock (_lock)
        {
            if (ById(itemId) is not { } entry) return;

            entry.Attempt?.Cancel();
            entry.Attempt = null;
            Complete(entry, path);
            entry.Record.Message = null;
            Publish(entry);
            _events.Add(() => WantedArrived?.Invoke());
        }

        Pump();
    }

    /// <summary>Forgets what no longer waits, and drops the items nothing else was waiting for.</summary>
    public void Discard(Func<ImportWant, bool> gone)
    {
        if (!Owns()) return;

        lock (_lock)
        {
            foreach (var entry in _entries.Where(e => e.Record.Wants.Any(gone)).ToList())
            {
                entry.Record.Wants.RemoveAll(w => gone(w));
                if (entry.Record.Wants.Count > 0 || entry.Record.State == DownloadState.Completed)
                {
                    Publish(entry);
                    continue;
                }

                entry.Attempt?.Cancel();
                entry.Attempt = null;
                Drop(entry);
            }
        }

        Pump();
    }

    private static void Complete(Entry entry, string file)
    {
        entry.Record.FilePath = file;
        entry.Record.State = DownloadState.Completed;
        entry.Progress = 100;
    }

    public IReadOnlyList<DownloadItem> Items
    {
        get { lock (_lock) return Current().Select(Snapshot).ToList(); }
    }

    public IReadOnlyList<IDownloadSource> Sources => _sources.ToList();

    public event Action? StateChanged;

    public bool IsPaused { get { lock (_lock) return _paused; } }

    public bool RunsElsewhere => !_owned.Task.IsCompleted;

    public bool HasRunning
    {
        get { lock (_lock) return _entries.Any(e => e.Record.State == DownloadState.Running); }
    }

    /// <summary>Lets the links and requests that name no game go on.</summary>
    public void GamesLoaded() => _gamesLoaded.TrySetResult();

    /// <summary>Completes once the downloads belong to this service.</summary>
    internal Task Owned => _owned.Task;

    /// <summary>Completes when nothing is being resolved or transferred.</summary>
    internal Task WhenIdle()
    {
        lock (_lock)
        {
            if (_working == 0) return Task.CompletedTask;
            _idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _idle.Task;
        }
    }

    public Task Enqueue(IReadOnlyList<DownloadRequest> requests, long? gameId = null) =>
        Owns() ? InTurn(() => EnqueueAsync(requests, gameId)) : Task.CompletedTask;

    private async Task EnqueueAsync(IReadOnlyList<DownloadRequest> requests, long? gameId)
    {
        if (gameId == null) await _gamesLoaded.Task;
        var games = await LoadGames();

        foreach (var request in requests)
        {
            var source = Source(request.Source);
            var game = gameId == null
                ? Choose(source, request.Reference, games)
                : games.FirstOrDefault(g => g.Game.Id == gameId);

            if (game == null)
            {
                _host.Tell(NotInCmm(source, request));
                continue;
            }

            lock (_lock) Add(game.Game.Id, request, fromLink: false);
        }

        Pump();
    }

    public Task ReceiveLink(string uri) => Owns() ? InTurn(() => ReceiveAsync(uri)) : Task.CompletedTask;

    private async Task ReceiveAsync(string uri)
    {
        await _gamesLoaded.Task;

        var request = ReadLink(uri);
        if (request == null)
        {
            _log.Log($"No download source reads {LinkText.Redacted(uri)}");
            _host.Tell($"Nothing in CMM reads {LinkText.Redacted(uri)} links.");
            return;
        }

        if (Claim(request)) return;

        var source = Source(request.Source);
        var game = Choose(source, request.Reference, await LoadGames());
        if (game == null)
        {
            _host.Tell(NotInCmm(source, request));
            return;
        }

        lock (_lock) Add(game.Game.Id, request, fromLink: true);
        Pump();
    }

    /// <summary>Waits for the games and until the downloads are this application's, so that nothing is lost.</summary>
    public async Task Adopt(IReadOnlyList<AdoptedDownload> files)
    {
        await _owned.Task;
        await _gamesLoaded.Task;
        await InTurn(() => AdoptAsync(files));
    }

    private async Task AdoptAsync(IReadOnlyList<AdoptedDownload> files)
    {
        var games = await LoadGames();

        foreach (var (request, path) in files)
        {
            var onDisk = !string.IsNullOrEmpty(path) && File.Exists(path);
            var game = (onDisk ? games.FirstOrDefault(g => Holds(g.Game.DownloadsFolderPath, path!)) : null)
                       ?? FirstFor(Source(request.Source), request.Reference, games);
            if (game == null)
            {
                _log.Log($"Left out of the download list, no game for it: {request.Name ?? request.Reference}");
                continue;
            }

            lock (_lock)
            {
                if (Find(game.Game.Id, request.Source, request.Reference) != null) continue;

                var entry = Append(game.Game.Id, request);
                entry.Record.FilePath = path ?? "";
                entry.Record.State = onDisk ? DownloadState.Completed : DownloadState.Interrupted;
                entry.Progress = onDisk ? 100 : 0;
                Publish(entry);
            }
        }

        _events.Run();
    }

    public void Cancel(long itemId)
    {
        if (!Owns()) return;

        lock (_lock)
        {
            if (ById(itemId) is not { Ended: false } entry) return;
            Stop(entry, DownloadState.Cancelled);
        }

        Pump();
    }

    public void CancelBatch()
    {
        if (!Owns()) return;

        lock (_lock)
        {
            _paused = false;
            foreach (var entry in _entries.Where(e => !e.AwaitsFile &&
                e.Record.State is DownloadState.Queued or DownloadState.WaitingForUser).ToList())
                Stop(entry, DownloadState.Cancelled);
        }

        _events.Add(() => StateChanged?.Invoke());
        Pump();
    }

    public void Retry(long itemId)
    {
        if (!Owns()) return;

        Entry? waiting = null;
        lock (_lock)
        {
            switch (ById(itemId))
            {
                case { AwaitsFile: true } entry:
                    if (entry.Record.Wants.Select(w => w.Page).FirstOrDefault(p => p != null) is { } address)
                        _events.Add(() => _host.OpenPage(address));
                    break;
                case { Record.State: DownloadState.WaitingForUser, AwaitsFile: false } entry:
                    waiting = entry;
                    break;
                case { Record.State: DownloadState.Failed or DownloadState.Cancelled or DownloadState.Interrupted } entry:
                    Requeue(entry);
                    break;
            }
        }

        if (waiting?.Record.Message is { } page) OpenPage(waiting, page);
        Pump();
    }

    public void Remove(long itemId)
    {
        if (!Owns()) return;

        lock (_lock)
        {
            if (ById(itemId) is not { } entry) return;
            entry.Attempt?.Cancel();
            entry.Attempt = null;
            Drop(entry);

            if (entry.Record.Wants.ToList() is { Count: > 0 } wants) _events.Add(() => GivenUp?.Invoke(wants));
        }

        Pump();
    }

    public void Pause()
    {
        if (!Owns()) return;

        lock (_lock) _paused = true;
        NotifyState();
    }

    public void Resume()
    {
        if (!Owns()) return;

        lock (_lock) _paused = false;
        NotifyState();
        Pump();
    }

    public async Task Install(long itemId)
    {
        InstallRequest? request = null;
        lock (_lock)
        {
            if (Current().FirstOrDefault(e => e.Record.Id == itemId) is not
                { Record.State: DownloadState.Completed } entry) return;

            if (entry.Record.Wants.Count > 0)
            {
                _events.Add(() => AnswerRequested?.Invoke(itemId));
            }
            else
            {
                var source = Source(entry.Record.Source);
                request = Describe(entry.Record) with
                {
                    Choices = entry.Record.Choices,
                    FolderToUpdate = source?.InstalledFolder(entry.Record.Reference),
                };
            }
        }

        _events.Run();
        if (request == null) return;

        if (!File.Exists(request.Path))
        {
            _host.Tell($"{Path.GetFileName(request.Path)} is no longer on disk.");
            return;
        }

        await _host.Install(request);
    }

    /// <summary>The name, version and group of the file at this path, or null when the list has none.</summary>
    public InstallRequest? Describe(string path)
    {
        lock (_lock)
        {
            var entry = Current().FirstOrDefault(e =>
                e.Record.State == DownloadState.Completed && SamePath(e.Record.FilePath, path));
            return entry == null ? null : Describe(entry.Record) with { Path = path };
        }
    }

    /// <summary>Drops the items of games that no longer exist.</summary>
    public async Task GamesChanged()
    {
        if (!_owned.Task.IsCompleted) return;

        var ids = (await _games.ListGamesAsync()).Select(g => g.Id).ToHashSet();

        lock (_lock)
        {
            foreach (var entry in _entries.Where(e => !ids.Contains(e.Record.GameId)).ToList())
            {
                entry.Attempt?.Cancel();
                entry.Attempt = null;
                Drop(entry);
            }
        }

        Pump();
    }

    /// <summary>Stops everything. What had not ended comes back as interrupted.</summary>
    public async Task Shutdown()
    {
        lock (_lock)
        {
            _closed = true;
            _closing.Cancel();
            foreach (var entry in _entries.Where(e => !e.Ended && !e.AwaitsFile).ToList())
                Stop(entry, DownloadState.Interrupted);
        }

        _events.Run();
        await WhenIdle();
        _ownership.Release();
    }

    private void NotifyState()
    {
        _events.Add(() => StateChanged?.Invoke());
        _events.Run();
    }

    private bool Owns()
    {
        if (_owned.Task.IsCompleted) return true;

        _host.Tell(RunningElsewhere);
        return false;
    }

    /// <summary>The list as it is, which is the other application's while this one does not own it.</summary>
    private IEnumerable<Entry> Current() =>
        _owned.Task.IsCompleted ? _entries : _store.Load().Select(r => new Entry(r));

    private void TakeOver()
    {
        lock (_lock)
        {
            _entries.AddRange(_store.Load().Select(r => new Entry(r)));
            foreach (var entry in _entries.Where(e => !e.Ended && !e.AwaitsFile)) Interrupt(entry);
            foreach (var entry in _entries) Notify(entry);
            _owned.SetResult();
        }

        NotifyState();
    }

    private async Task TakeOverWhenFreeAsync()
    {
        try
        {
            while (true)
            {
                await _clock.Delay(TakeOverEvery, _closing.Token);
                if (_ownership.TryTake()) break;
                NotifyState();
            }

            TakeOver();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log.LogError("Could not take over the downloads", ex); }
    }

    private Task InTurn(Func<Task> work)
    {
        lock (_lock) return _intake = After(_intake, work);

        static async Task After(Task previous, Func<Task> work)
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
            await work();
        }
    }

    private DownloadRequest? ReadLink(string link)
    {
        foreach (var source in _sources.ToList())
        {
            try
            {
                if (source.Read(link) is { } request) return request;
            }
            catch (Exception ex)
            {
                _log.LogError($"{source.Id} could not read {LinkText.Redacted(link)} ({ex.GetType().Name})");
            }
        }

        return null;
    }

    private IDownloadSource? Source(string id) => _sources.FirstOrDefault(s => s.Id == id);

    private async Task<List<Candidate>> LoadGames()
    {
        var open = _host.OpenGameId;
        return (await _games.ListGamesAsync()).Select(g =>
        {
            var support = _supports.GetSupportById(g.GameSupportId);
            return new Candidate(g, new ManagedGame(g.Id, g.DisplayName, g.Id == open,
                support.NexusDomain, support.GameId));
        }).ToList();
    }

    private Candidate? Choose(IDownloadSource? source, string reference, List<Candidate> games)
    {
        if (FirstFor(source, reference, games) is { } match) return match;

        var open = games.FirstOrDefault(g => g.Managed.IsOpen);
        return open != null && IsFor(source, reference, open) == null ? open : null;
    }

    private Candidate? FirstFor(IDownloadSource? source, string reference, List<Candidate> games) =>
        games.OrderByDescending(g => g.Managed.IsOpen)
            .FirstOrDefault(g => IsFor(source, reference, g) == true);

    private bool? IsFor(IDownloadSource? source, string reference, Candidate game)
    {
        try { return source?.IsFor(reference, game.Managed); }
        catch (Exception ex)
        {
            _log.LogError($"{source!.Id} could not tell whether a file is for {game.Managed.Name}", ex);
            return null;
        }
    }

    private static string NotInCmm(IDownloadSource? source, DownloadRequest request) =>
        $"Not downloaded: the game of {request.Name ?? source?.DisplayName ?? request.Source} is not in CMM.";

    /// <summary>A link that answers a waiting item is resolved at once, whatever else is running.</summary>
    private bool Claim(DownloadRequest request)
    {
        lock (_lock)
        {
            var entry = _entries.FirstOrDefault(e => e.Record.State == DownloadState.WaitingForUser &&
                e.Record.Source == request.Source && e.Record.Reference == request.Reference);
            if (entry == null || _closed) return false;

            entry.Grant = request.Grant;
            entry.FromLink = true;
            entry.Progress = 0;
            entry.Record.Message = null;
            entry.Record.State = DownloadState.Running;
            Publish(entry);
            Start(entry, holdsSlot: false, holdsSource: false);
        }

        Pump();
        return true;
    }

    private void Add(long gameId, DownloadRequest request, bool fromLink)
    {
        if (_closed) return;

        var entry = Find(gameId, request.Source, request.Reference);
        if (entry is { Ended: false }) return;

        if (entry == null) entry = Append(gameId, request);
        else Update(entry.Record, request);

        entry.Grant = request.Grant;
        Requeue(entry);
        entry.FromLink = fromLink;
    }

    private Entry Append(long gameId, DownloadRequest request)
    {
        var entry = NewEntry(gameId, request, _clock.UtcNow,
            _entries.Count == 0 ? 0 : _entries[^1].Record.Position + 1);
        _entries.Add(entry);
        return entry;
    }

    private static Entry NewEntry(long gameId, DownloadRequest request, DateTime addedAt, long position)
    {
        var entry = new Entry(new DownloadRecord
        {
            GameId = gameId, Position = position, Source = request.Source,
            Reference = request.Reference, AddedAt = addedAt,
        });
        Update(entry.Record, request);
        return entry;
    }

    private static void Update(DownloadRecord record, DownloadRequest request)
    {
        record.Name = request.Name ?? record.Name;
        record.Version = request.Version ?? record.Version;
        record.Group = request.Group ?? record.Group;
        record.Choices = request.Choices ?? record.Choices;
    }

    private void Requeue(Entry entry)
    {
        if (_closed) return;

        entry.FromLink = false;
        entry.Progress = 0;
        if (entry.Record.Source.Length == 0)
        {
            entry.Record.State = DownloadState.WaitingForUser;
        }
        else
        {
            entry.Record.State = DownloadState.Queued;
            entry.Record.Message = null;
        }
        Publish(entry);
    }

    private void Stop(Entry entry, DownloadState state)
    {
        entry.Attempt?.Cancel();
        entry.Attempt = null;
        entry.Grant = null;
        entry.Progress = 0;
        entry.Record.State = state;
        if (!entry.Unsourced) entry.Record.Message = null;
        Publish(entry);
    }

    private void Interrupt(Entry entry)
    {
        entry.Record.State = DownloadState.Interrupted;
        entry.Record.Message = null;
        DeleteLeftovers(entry.Record);
        Save(entry.Record);
    }

    private void DeleteLeftovers(DownloadRecord record)
    {
        if (record.FilePath.Length == 0) return;

        try
        {
            var folder = Path.GetDirectoryName(record.FilePath);
            if (!Directory.Exists(folder)) return;

            foreach (var part in Directory.GetFiles(folder, $"*.cmm{record.Id}-*.part")) File.Delete(part);
        }
        catch (Exception ex) { _log.LogError($"Could not delete the unfinished file of {record.Name}", ex); }
    }

    private void Drop(Entry entry)
    {
        _entries.Remove(entry);
        try { _store.Delete(entry.Record.Id); }
        catch (Exception ex) { _log.LogError("Could not remove a download from the list", ex); }

        var gone = Snapshot(entry) with { State = DownloadState.Removed };
        _events.Add(() => Changed?.Invoke(gone));
    }

    private void Save(DownloadRecord record)
    {
        try { _store.Save(record); }
        catch (Exception ex) { _log.LogError($"Could not save the download {record.Reference}", ex); }
    }

    private void Publish(Entry entry)
    {
        Save(entry.Record);
        Notify(entry);
    }

    private void Notify(Entry entry)
    {
        var item = Snapshot(entry);
        _events.Add(() => Changed?.Invoke(item));
    }

    private void Pump()
    {
        lock (_lock)
        {
            foreach (var entry in _entries)
            {
                if (_closed) break;
                if (entry.Record.State != DownloadState.Queued || entry.Attempt != null) continue;

                var asked = entry.FromLink || entry.Grant != null;
                var source = entry.Record.Source;
                if (!asked && (_paused || _resolving.Contains(source) || IsWaiting(source))) continue;
                if (!_slots.TryTake()) break;

                if (!asked) _resolving.Add(source);
                entry.Record.State = DownloadState.Running;
                Publish(entry);
                Start(entry, holdsSlot: true, holdsSource: !asked);
            }
        }

        _events.Run();
    }

    private bool IsWaiting(string source) =>
        _entries.Any(e => e.Record.State == DownloadState.WaitingForUser && e.Record.Source == source);

    private void Start(Entry entry, bool holdsSlot, bool holdsSource)
    {
        var attempt = entry.Attempt = new CancellationTokenSource();
        var number = ++entry.Attempts;
        _working++;
        _ = Task.Run(() => RunAsync(entry, attempt, number, holdsSlot, holdsSource));
    }

    private async Task RunAsync(Entry entry, CancellationTokenSource attempt, int number,
        bool holdsSlot, bool holdsSource)
    {
        var ct = attempt.Token;
        string? grant = null;

        void ReleaseSource()
        {
            if (!holdsSource) return;
            holdsSource = false;
            _resolving.Remove(entry.Record.Source);
        }

        try
        {
            var source = Source(entry.Record.Source);
            if (source == null)
            {
                Fail(entry, attempt, $"The download source '{entry.Record.Source}' is not installed.");
                return;
            }

            DownloadRequest request;
            lock (_lock)
            {
                ct.ThrowIfCancellationRequested();
                grant = entry.Grant;
                entry.Grant = null;
                request = Request(entry.Record, grant);
            }

            var answer = await Task.Run(() => source.ResolveAsync(request, ct), ct).WaitAsync(ct);

            switch (answer)
            {
                case DownloadAnswer.Ready ready:
                    lock (_lock) ReleaseSource();
                    Pump();
                    if (!holdsSlot)
                    {
                        lock (_lock) SetState(entry, attempt, DownloadState.Queued);
                        _events.Run();
                        await _slots.TakeAsync(ct);
                        holdsSlot = true;
                        lock (_lock) SetState(entry, attempt, DownloadState.Running);
                        _events.Run();
                    }

                    await TransferAsync(entry, attempt, number, ready);
                    break;

                case DownloadAnswer.NeedsUser needs:
                    bool open;
                    lock (_lock)
                    {
                        if (entry.Attempt != attempt) return;

                        entry.FromLink = false;
                        open = !IsWaiting(entry.Record.Source);
                        entry.Record.State = open ? DownloadState.WaitingForUser : DownloadState.Queued;
                        entry.Record.Message = open ? needs.Page : null;
                        entry.Attempt = null;
                        ReleaseSource();
                        Publish(entry);
                    }

                    if (open) OpenPage(entry, needs.Page);
                    break;

                case DownloadAnswer.Expands expands:
                    lock (_lock) Expand(entry, attempt, expands.Requests);
                    break;

                case DownloadAnswer.Refused refused:
                    Fail(entry, attempt, Hide(refused.Message, grant));
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var message = Hide(ex.Message, grant);
            _log.LogError($"Download of {entry.Record.Reference} from {entry.Record.Source} failed",
                grant != null && ex.ToString().Contains(grant) ? new IOException(message) : ex);
            Fail(entry, attempt, message);
        }
        finally
        {
            lock (_lock)
            {
                ReleaseSource();
                if (entry.Attempt == attempt) entry.Attempt = null;
            }

            if (holdsSlot) _slots.Return();
            Pump();

            TaskCompletionSource? idle = null;
            lock (_lock)
            {
                if (--_working == 0) (idle, _idle) = (_idle, null);
            }

            idle?.SetResult();
        }
    }

    private async Task TransferAsync(Entry entry, CancellationTokenSource attempt, int number,
        DownloadAnswer.Ready ready)
    {
        var game = await _games.LoadGameAsync(entry.Record.GameId);
        if (string.IsNullOrWhiteSpace(game?.DownloadsFolderPath))
        {
            Fail(entry, attempt, "This game has no downloads folder. Set one in its settings.");
            return;
        }

        Directory.CreateDirectory(game.DownloadsFolderPath);

        string destination, part;
        lock (_lock)
        {
            if (entry.Attempt != attempt) return;

            var record = entry.Record;
            if (record.Name.Length == 0) record.Name = ready.Name ?? "";
            record.Version ??= ready.Version;
            record.Group ??= ready.Group;
            record.FilePath = destination = FreePath(entry, game.DownloadsFolderPath, SafeFileName.From(ready.FileName));
            part = $"{destination}.cmm{record.Id}-{number}.part";
            Publish(entry);
        }

        _events.Run();

        var hashes = await _transfer.DownloadAsync(ready.Url, part, percent =>
        {
            lock (_lock)
            {
                if (entry.Attempt != attempt || (int)percent == (int)entry.Progress) return;
                entry.Progress = percent;
                Notify(entry);
            }

            _events.Run();
        }, attempt.Token);

        lock (_lock)
        {
            if (entry.Attempt != attempt)
            {
                File.Delete(part);
                return;
            }

            File.Move(part, destination, overwrite: true);
            try { _packages?.Remember(destination, hashes); }
            catch (Exception ex) { _log.LogError($"Could not keep the hashes of {Path.GetFileName(destination)}", ex); }
            entry.Attempt = null;
            entry.Progress = 100;
            entry.Record.State = DownloadState.Completed;
            Publish(entry);

            var item = Snapshot(entry);
            _events.Add(() => Completed?.Invoke(item));
            if (entry.Record.Wants.Count > 0) _events.Add(() => WantedArrived?.Invoke());
        }
    }

    /// <summary>A file the item does not already own is never written over.</summary>
    private string FreePath(Entry entry, string folder, string fileName)
    {
        for (var number = 1; ; number++)
        {
            var path = Path.Combine(folder, number == 1 ? fileName : SafeFileName.Numbered(fileName, number));
            if (_entries.Any(e => e != entry && SamePath(e.Record.FilePath, path))) continue;
            if (SamePath(entry.Record.FilePath, path) || !Path.Exists(path)) return path;
        }
    }

    private void Expand(Entry parent, CancellationTokenSource attempt, IReadOnlyList<DownloadRequest> requests)
    {
        if (parent.Attempt != attempt) return;

        var ancestors = new HashSet<(string, string)>(parent.Ancestors)
        {
            (parent.Record.Source, parent.Record.Reference),
        };

        if (requests.Count == 0)
        {
            Fail(parent, attempt, "There is nothing to download in it.");
            return;
        }

        var at = _entries.IndexOf(parent);
        parent.Attempt = null;
        Drop(parent);

        var added = new List<Entry>();
        foreach (var request in requests)
        {
            if (ancestors.Contains((request.Source, request.Reference))) continue;

            var existing = Find(parent.Record.GameId, request.Source, request.Reference)
                           ?? added.FirstOrDefault(e => e.Record.Source == request.Source &&
                                                        e.Record.Reference == request.Reference);
            if (existing != null)
            {
                if (!existing.Ended) continue;
                Update(existing.Record, request);
                existing.Grant = request.Grant;
                Requeue(existing);
                continue;
            }

            var entry = NewEntry(parent.Record.GameId, request, parent.Record.AddedAt, 0);
            entry.Grant = request.Grant;
            entry.Record.State = DownloadState.Queued;
            entry.Ancestors = ancestors;
            added.Add(entry);
        }

        _entries.InsertRange(at, added);
        Renumber(at);
        foreach (var entry in added) Publish(entry);
    }

    private void Renumber(int from)
    {
        var position = from == 0 ? 0 : _entries[from - 1].Record.Position + 1;
        for (var i = from; i < _entries.Count; i++, position++)
        {
            var entry = _entries[i];
            if (entry.Record.Position == position) continue;
            entry.Record.Position = position;
            if (entry.Record.Id != 0) Save(entry.Record);
        }
    }

    private void SetState(Entry entry, CancellationTokenSource attempt, DownloadState state)
    {
        if (entry.Attempt != attempt) return;
        entry.Record.State = state;
        Publish(entry);
    }

    private void Fail(Entry entry, CancellationTokenSource attempt, string message)
    {
        lock (_lock)
        {
            if (entry.Attempt != attempt) return;

            entry.Attempt = null;
            entry.Progress = 0;
            entry.Record.State = DownloadState.Failed;
            entry.Record.Message = message;
            Publish(entry);
        }
    }

    private void OpenPage(Entry entry, string page)
    {
        var failure = FileTransfer.IsWeb(page) ? _host.OpenPage(page) : "Not a web address.";
        if (failure == null) return;

        _log.LogError($"Could not open the page of {entry.Record.Reference}: {failure}");
        _host.Tell($"Could not open the browser. The page to open is {page}");
    }

    private Entry? ById(long id) => _entries.FirstOrDefault(e => e.Record.Id == id);

    private Entry? Find(long gameId, string source, string reference) => _entries.FirstOrDefault(e =>
        e.Record.GameId == gameId && e.Record.Source == source && e.Record.Reference == reference);

    private static string Hide(string text, string? grant) =>
        string.IsNullOrEmpty(grant) ? text : text.Replace(grant, "...");

    private static bool Holds(string folder, string file) =>
        !string.IsNullOrWhiteSpace(folder) && SamePath(Path.GetDirectoryName(Path.GetFullPath(file))!, folder);

    private static bool SamePath(string one, string other) =>
        one.Length > 0 && other.Length > 0 &&
        string.Equals(Path.TrimEndingDirectorySeparator(one), Path.TrimEndingDirectorySeparator(other),
            StringComparison.OrdinalIgnoreCase);

    private static DownloadRequest Request(DownloadRecord record, string? grant) => new(record.Source, record.Reference)
    {
        Name = record.Name.Length == 0 ? null : record.Name,
        Version = record.Version,
        Group = record.Group,
        Choices = record.Choices,
        Grant = grant,
    };

    private static InstallRequest Describe(DownloadRecord record) => new(record.FilePath)
    {
        Name = record.Name.Length == 0 ? null : record.Name,
        Version = record.Version,
        Group = record.Group,
        Origin = record.Source.Length == 0 ? null : new ModOrigin(record.Source, record.Reference),
    };

    private static DownloadItem Snapshot(Entry entry)
    {
        var record = entry.Record;
        var fileName = record.FilePath.Length == 0 ? null : Path.GetFileName(record.FilePath);
        return new DownloadItem(record.Id, record.GameId, record.Source, record.Reference)
        {
            Name = record.Name.Length > 0 ? record.Name : fileName ?? record.Reference,
            FileName = fileName,
            Version = record.Version,
            Group = record.Group,
            State = record.State,
            Progress = record.State == DownloadState.Completed ? 100 : entry.Progress,
            Message = record.Message,
            FilePath = record.State == DownloadState.Completed ? record.FilePath : null,
            AddedAt = record.AddedAt,
            ForImport = record.Wants.Count > 0,
            Page = record.Wants.Select(w => w.Page).FirstOrDefault(page => page != null),
        };
    }

    private sealed record Candidate(Game Game, ManagedGame Managed);

    private sealed class Entry(DownloadRecord record)
    {
        public DownloadRecord Record { get; } = record;
        public double Progress { get; set; }
        public string? Grant { get; set; }

        /// <summary>The user asked for this one just now, so pause and a waiting page do not hold it.</summary>
        public bool FromLink { get; set; }

        public CancellationTokenSource? Attempt { get; set; }
        public int Attempts { get; set; }
        public HashSet<(string, string)> Ancestors { get; set; } = [];

        /// <summary>No source can fetch it.</summary>
        public bool Unsourced => Record.Source.Length == 0;

        public bool AwaitsFile => Unsourced && Record.State == DownloadState.WaitingForUser;

        public bool Ended => Record.State is DownloadState.Completed or DownloadState.Failed
            or DownloadState.Cancelled or DownloadState.Interrupted;
    }
}
