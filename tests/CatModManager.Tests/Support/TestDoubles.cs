using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Vfs;
using CatModManager.PluginSdk;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Tests.Support;


public class MockPathService : ICatPathService
{
    public string BaseDataPath      { get; set; } = "";
    public string GameSupportsPath  => Path.Combine(BaseDataPath, "game_definitions");
    public string DownloadsPath     => Path.Combine(BaseDataPath, "downloads");
}

public class MockModScanner : IModScanner
{
    public IEnumerable<Mod> ModsToReturn { get; set; } = Enumerable.Empty<Mod>();

    public Task<IEnumerable<Mod>> ScanDirectoryAsync(string path) => Task.FromResult(ModsToReturn);
}

public class FakeOverwriteRegistry : IOverwriteRegistry
{
    private readonly Dictionary<long, Dictionary<string, string>> _byGame = new();

    public Task<IReadOnlyDictionary<string, string>> LoadAsync(long gameId) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(
            _byGame.TryGetValue(gameId, out var folders) ? folders : new Dictionary<string, string>());

    public Task<IReadOnlyList<(string Path, long ProfileId)>> OwnersAsync() =>
        Task.FromResult<IReadOnlyList<(string Path, long ProfileId)>>([]);

    public Task RegisterAsync(long gameId, string folderPath, string mountPointId, long profileId = 0)
    {
        if (!_byGame.TryGetValue(gameId, out var folders))
            _byGame[gameId] = folders = new Dictionary<string, string>(StringComparer.Ordinal);

        folders[ModFolderReconciler.PathKey(folderPath)] = mountPointId;
        return Task.CompletedTask;
    }

    public Task DisownAsync(long profileId, string folderPath) => Task.CompletedTask;

    public Task ForgetAsync(long gameId, string folderPath)
    {
        if (_byGame.TryGetValue(gameId, out var folders))
            folders.Remove(ModFolderReconciler.PathKey(folderPath));
        return Task.CompletedTask;
    }
}

public class MockProcessService : IProcessService
{
    public Task<ProcessRunResult> StartProcessAsync(
        string file, string args, bool admin = false, bool waitForChildren = true, string? watch = null,
        CancellationToken ct = default, IProgress<LaunchPhase>? phase = null)
        => Task.FromResult(new ProcessRunResult(true, false));

    public Task OpenFolderAsync(string path) => Task.CompletedTask;
    public Task OpenUrlAsync(string url)      => Task.CompletedTask;
}

public class MockModManagementService : IModManagementService
{
    /// <summary>
    /// Where an install claims to have put the mod. Left null, each call answers with the target it
    /// was given, which is what a test that does not care about the path wants. Set it to make every
    /// install land somewhere chosen — how the tests about a mod installed outside the mods folder
    /// arrange their subject.
    /// </summary>
    public string? ResultPath { get; set; }


    public Task<string> InstallModFromMappingAsync(
        string archive, string name, string target, FileMapping map, string? only = null,
        IProgress<double>? progress = null, CancellationToken ct = default, ICollection<FileMove>? copied = null, OverMod? over = null)
        => Task.FromResult(ResultPath ?? target);

}

public class MockFileService : StubFileService
{
    /// <summary>Makes every path appear to exist, for tests about what happens when it does.</summary>
    public bool ForceExists { get; set; }

    /// <summary>Directories this was told to delete, and what it was told to copy where.</summary>
    public List<string> DeletedDirectories { get; } = new();
    public List<(string From, string To)> CopiedDirectories { get; } = new();

    /// <summary>What any folder is told to hold.</summary>
    public string[] Folders { get; set; } = [];

    public override string[] GetDirectories(string path) => Folders;

    public override bool FileExists(string path)      => ForceExists;
    public override bool DirectoryExists(string path) => ForceExists;

    public override void DeleteDirectory(string path, bool recursive) => DeletedDirectories.Add(path);
    public override void CopyDirectory(string source, string destination) =>
        CopiedDirectories.Add((source, destination));
}

public class MockConfigService : IConfigService
{
    public AppConfig Current { get; } = new();
    public void Save() { }
    public void Load() { }
}

public class MockGameSupportService : IGameSupportService
{
    public IGameSupport Default => new GenericGameSupport();
    public void RefreshSupports() { }
    public IEnumerable<IGameSupport> GetAllSupports() => new[] { Default };
    public IGameSupport GetSupportById(string? id)    => Default;
    public IGameSupport DetectSupport(string? path)   => Default;
}

/// <summary>
/// Keeps what is mounted and whose it is, the way the real one does.
///
/// Not a stub that answers each call in isolation: the coordinator reads the mounted state back out
/// of here rather than holding its own, so a double that forgets what it was told cannot be mounted
/// at all.
/// </summary>
public class MockVfsOrchestrationService : IVfsOrchestrationService
{
    private readonly List<MountOwner?> _owners = new();

    public bool IsMounted => _owners.Count > 0;
    public IReadOnlyList<MountOwner?> MountedOwners => _owners;

    public int MountCount   { get; private set; }
    public int UnmountCount { get; private set; }

    /// <summary>Whom the last unmount was told to take down. Null means it was told all of them.</summary>
    public MountOwner? LastUnmountAskedFor { get; private set; }

    /// <summary>What <see cref="AdoptExistingMounts"/> finds, and whose it is.</summary>
    public List<string>     Adoptable    { get; } = new();
    public MountOwner?      AdoptedOwner { get; set; }

    public IReadOnlyList<MountAftermath> PendingReview { get; set; } = [];
    public Func<MountOwner>? OpenProfile { get; set; }
    public Task<int> ApplyPendingAsync(long gameId, IReadOnlyDictionary<string, CaptureTarget>? captureRoots = null) => Task.FromResult(0);
    public int CapturedWhileUnmounting { get; set; }
    public int NotCaptured { get; set; }
    public IReadOnlyList<string> EditedInPlace { get; set; } = [];

    public Func<MountOptions, OperationResult>? MountResult { get; set; }

    /// <summary>
    /// Mounted, for the game and profile the coordinator under test names. Mounted is no longer one
    /// flag: a double that says "something is mounted" without saying what for is one the
    /// coordinator reads as somebody else's.
    /// </summary>
    public void SetMounted(bool value, long gameId = 0, string profileName = "")
    {
        _owners.Clear();
        if (value) _owners.Add(new MountOwner(gameId, profileName));
    }

    /// <summary>
    /// Held partway through a mount, the way <see cref="HoldUnmountOpen"/> holds an unmount. Null
    /// means mount without pausing.
    /// </summary>
    public TaskCompletionSource? HoldMountOpen { get; set; }

    public async Task<OperationResult> MountAsync(MountOptions options)
    {
        var result = MountResult?.Invoke(options) ?? OperationResult.Success();
        if (!result.IsSuccess) return result;

        if (HoldMountOpen is { } held) await held.Task;

        MountCount++;
        _owners.Add(new MountOwner(options.GameId, options.ProfileName));
        return result;
    }

    /// <summary>
    /// Held partway through an unmount, so a test can see what the rest of the app makes of a
    /// teardown that has started and not finished. Null means unmount without pausing.
    /// </summary>
    public TaskCompletionSource? HoldUnmountOpen { get; set; }

    public async Task<OperationResult> UnmountAsync(MountOwner? only = null)
    {
        UnmountCount++;
        LastUnmountAskedFor = only;

        if (HoldUnmountOpen is { } held) await held.Task;

        if (only == null) _owners.Clear();
        else              _owners.RemoveAll(o => o == only.Value);

        return OperationResult.Success();
    }

    public IReadOnlyList<string> AdoptExistingMounts()
    {
        if (Adoptable.Count > 0) _owners.Add(AdoptedOwner);
        return Adoptable;
    }
}

/// <summary>Swallows everything. For tests where a plugin needs a logger and the log is not the subject.</summary>
public sealed class SilentLogger : CatModManager.PluginSdk.IPluginLogger
{
    public void Log(string message) { }
    public void LogError(string message, Exception? ex = null) { }
}

/// <summary>Remembers nothing. For tests where the store is a dependency and not a subject.</summary>
public class NullHardlinkStateStore : IHardlinkStateStore
{
    public virtual void Save(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries) { }
    public virtual IReadOnlyList<HardlinkStateEntry> Load(string? mountPoint) => Array.Empty<HardlinkStateEntry>();
    public virtual void Replace(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries) { }
    public virtual void Restamp(IReadOnlyDictionary<string, DateTime> changedAtByDestPath) { }
    public virtual void Clear(string? mountPoint) { }
    public virtual void BeginMount(string mountPoint, DateTime startedAtUtc) { }
    public virtual DateTime? MountStart(string mountPoint) => null;
    public virtual void RecordExistingFiles(string mountPoint, IReadOnlyList<string> names) { }
    public virtual IReadOnlyList<string>? ExistingFiles(string mountPoint) => null;
    public virtual void RecordOwner(string mountPoint, MountOwner owner) { }
    public virtual MountOwner? OwnerOf(string mountPoint) => null;
    public virtual IReadOnlyList<string> StartedMounts() => Array.Empty<string>();
    public virtual void SaveUnanswered(string mountPoint, IReadOnlyList<AppearedFile> files) { }
    public virtual IReadOnlyList<AppearedFile> Unanswered(string mountPoint) => Array.Empty<AppearedFile>();
    public virtual void RecordWorkingFolders(string mountPoint, IReadOnlyList<string> folders) { }
    public virtual IReadOnlyList<string> WorkingFolders(string mountPoint) => Array.Empty<string>();
    public virtual void RecordCaptureTarget(string mountPoint, string root, string mountPointId) { }
    public virtual (string Root, string MountPointId)? CaptureTargetOf(string mountPoint) => null;
}

/// <summary>
/// Remembers what it was told, keyed by mount point the way the real one is.
///
/// Deliberately not a bag of entries that ignores the mount point: recovery after a crash reads back
/// per mount point, and a double that answers every question with everything it has cannot fail the
/// way the real store would.
/// </summary>
public class MemoryHardlinkStateStore : IHardlinkStateStore
{
    private readonly Dictionary<string, List<HardlinkStateEntry>> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime>                 _starts  = new(StringComparer.Ordinal);

    public void Save(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries)
    {
        if (!_entries.TryGetValue(mountPoint, out var list))
            _entries[mountPoint] = list = new List<HardlinkStateEntry>();
        list.AddRange(entries);
    }

    public void Restamp(IReadOnlyDictionary<string, DateTime> changedAtByDestPath)
    {
        foreach (var list in _entries.Values)
            for (var i = 0; i < list.Count; i++)
                if (changedAtByDestPath.TryGetValue(list[i].DestPath, out var changed))
                    list[i] = list[i] with { ChangedAt = changed };
    }

    public void Replace(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries) =>
        _entries[mountPoint] = entries.ToList();

    public IReadOnlyList<HardlinkStateEntry> Load(string? mountPoint) =>
        mountPoint == null
            ? _entries.Values.SelectMany(e => e).ToList()
            : _entries.TryGetValue(mountPoint, out var list) ? list.ToList() : [];

    public void Clear(string? mountPoint)
    {
        if (mountPoint == null) { _entries.Clear(); _starts.Clear(); _existing.Clear(); return; }
        _entries.Remove(mountPoint);
        _starts.Remove(mountPoint);
        _existing.Remove(mountPoint);
    }

    public void BeginMount(string mountPoint, DateTime startedAtUtc)
    {
        _starts[mountPoint] = startedAtUtc;
        _existing.Remove(mountPoint);
    }

    private readonly Dictionary<string, List<string>> _existing = new(StringComparer.Ordinal);

    public void RecordExistingFiles(string mountPoint, IReadOnlyList<string> names) =>
        _existing[mountPoint] = names.ToList();

    public IReadOnlyList<string>? ExistingFiles(string mountPoint) =>
        _existing.TryGetValue(mountPoint, out var names) ? names.ToList() : null;

    public DateTime? MountStart(string mountPoint) =>
        _starts.TryGetValue(mountPoint, out var t) ? t : null;

    public IReadOnlyList<string> StartedMounts() => _starts.Keys.ToList();

    private readonly Dictionary<string, MountOwner> _owners = new(StringComparer.Ordinal);

    public void RecordOwner(string mountPoint, MountOwner owner) => _owners[mountPoint] = owner;

    public MountOwner? OwnerOf(string mountPoint) =>
        _owners.TryGetValue(mountPoint, out var o) ? o : null;

    private readonly Dictionary<string, List<AppearedFile>> _unanswered = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>>       _working    = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string, string)>   _captureTargets = new(StringComparer.Ordinal);

    public void SaveUnanswered(string mountPoint, IReadOnlyList<AppearedFile> files) =>
        _unanswered[mountPoint] = files.ToList();

    public IReadOnlyList<AppearedFile> Unanswered(string mountPoint) =>
        _unanswered.TryGetValue(mountPoint, out var f) ? f.ToList() : [];

    public void RecordWorkingFolders(string mountPoint, IReadOnlyList<string> folders) =>
        _working[mountPoint] = folders.ToList();

    public IReadOnlyList<string> WorkingFolders(string mountPoint) =>
        _working.TryGetValue(mountPoint, out var f) ? f.ToList() : [];

    public void RecordCaptureTarget(string mountPoint, string root, string mountPointId) =>
        _captureTargets[mountPoint] = (root, mountPointId);

    public (string Root, string MountPointId)? CaptureTargetOf(string mountPoint) =>
        _captureTargets.TryGetValue(mountPoint, out var t) ? t : null;
}

/// <summary>
/// Reports where the report is made. <c>Progress&lt;T&gt;</c> posts to the thread pool when there is
/// no synchronization context, which a test would then be racing.
/// </summary>
public sealed class InlineProgress<T> : IProgress<T>
{
    private readonly Action<T> _onReport;

    public InlineProgress(Action<T> onReport) => _onReport = onReport;

    public void Report(T value) => _onReport(value);
}

/// <summary>
/// Spends no time at all. Waiting returns at once and moves the clock by what it was asked to wait,
/// so a deadline measured in minutes is reached in microseconds and the code under test cannot tell.
/// </summary>
public sealed class VirtualClock : IClock
{
    public DateTime UtcNow { get; private set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public Task Delay(TimeSpan duration, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        UtcNow += duration;
        return Task.CompletedTask;
    }
}
