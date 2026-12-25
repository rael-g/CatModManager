using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Vfs;
using CatModManager.PluginSdk;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>
/// Coordinates mount / unmount operations across one or more mount points.
/// Each active mount point gets its own <see cref="CatVirtualFileSystem"/> instance,
/// so mod files can be hard-linked into different target directories simultaneously.
/// </summary>
public class VfsOrchestrationService : IVfsOrchestrationService
{
    private readonly IConflictResolver               _resolver;
    private readonly IHardlinkStateStore             _stateStore;
    private readonly ILogService                     _logService;
    private readonly IReadOnlyList<IVfsLifecycleHook> _vfsHooks;
    private readonly IReadOnlyList<IDeployPathRewriter> _pathRewriters;

    /// <summary>
    /// Builds the deployment driver for a resolved mount target.
    ///
    /// Injectable because the real factory decides between a FUSE mount and hard links by probing
    /// the machine — which makes the orchestration logic here (hook ordering, the already-mounted
    /// guard, unmount cleanup) impossible to test without touching a real filesystem.
    /// </summary>
    private readonly Func<string?, string?, IFileSystemDriver> _driverFactory;

    private readonly IDispositionApplier? _dispositions;
    private readonly IOverwriteRegistry?  _overwrites;
    private readonly IProfileService?     _profiles;
    private readonly Action?              _beforeMount;

    /// <inheritdoc/>
    public Func<MountOwner>? OpenProfile { private get; set; }

    /// <summary>
    /// One mount: every mount point deployed at once for one game and profile.
    ///
    /// Mount points within a deployment nest and are settled against each other. Two deployments are
    /// two games' folders and share nothing, which is why more than one can stand at a time. Whether
    /// that is allowed is a rule kept above this — a mechanism that cannot do it is a rule nobody
    /// can change their mind about.
    /// </summary>
    private sealed class Deployment
    {
        public required MountOwner Owner          { get; init; }
        public required string     GameFolderPath { get; init; }

        public List<CatVirtualFileSystem> Points { get; } = new();
    }

    private readonly List<Deployment> _deployments = new();

    private IEnumerable<CatVirtualFileSystem> AllPoints => _deployments.SelectMany(d => d.Points);

    /// <summary>
    /// What each mount point looked like once its links came out, collected as the drivers report it
    /// and drained by the unmount that asked for it.
    /// </summary>
    private readonly List<MountAftermath> _aftermath = new();

    /// <summary>
    /// Mount points standing with no <see cref="CatVirtualFileSystem"/> behind them: found already
    /// standing when the app opened, or left by a mount that failed and could not take everything
    /// back out. Taking them down is driven from what was recorded.
    /// </summary>
    private readonly List<string> _adopted = new();

    /// <summary>
    /// What has come down of the adopted mount points and is not surveyed yet. Outlives an unmount
    /// that fails on a later one, which is when the record of those already down is gone from the
    /// store.
    /// </summary>
    private readonly List<RevertedMount> _recovered      = new();
    private readonly HashSet<string>     _recoveredPaths = new();
    private readonly List<string>        _recoveredEdits = new();

    /// <summary>
    /// Where captures out of each mounted target are kept, by resolved target path, along with the
    /// mount point the folder belongs to.
    /// </summary>
    private readonly Dictionary<string, (string Root, string MountPointId)> _captureRoots = new();

    /// <summary>
    /// Which game and profile each mount point was deployed for, by resolved target path.
    ///
    /// The answers about what a session left belong to the game whose folder it was — so with more
    /// than one deployment standing, a single current game is the wrong thing to apply them against.
    /// </summary>
    private readonly Dictionary<string, MountOwner> _ownerByMountPoint = new(StringComparer.Ordinal);

    public IReadOnlyList<MountAftermath> PendingReview { get; private set; } = [];

    /// <summary>
    /// Serialises every mount and unmount, across all callers.
    ///
    /// Without it, an unmount still restoring backups and a mount starting concurrently race on the
    /// same paths: the mount checks <c>File.Exists(dest)</c>, sees nothing, and by the time it calls
    /// <c>link()</c> the unmount has moved the original back into place — EEXIST, mid-mount, with a
    /// half-deployed tree. The command attribute on the UI button cannot cover this: mount and
    /// unmount are also reached by launching the game and by running an external tool.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <inheritdoc/>
    public int CapturedWhileUnmounting { get; private set; }

    /// <inheritdoc/>
    public int NotCaptured { get; private set; }

    /// <inheritdoc/>
    public IReadOnlyList<string> EditedInPlace { get; private set; } = [];

    public bool IsMounted => _adopted.Count > 0 || AllPoints.Any(v => v.IsMounted);

    public IReadOnlyList<MountOwner?> MountedOwners
    {
        get
        {
            var owners = new List<MountOwner?>();

            foreach (var deployment in _deployments)
                if (deployment.Points.Count > 0) owners.Add(deployment.Owner);

            foreach (var owner in _adopted.Select(_stateStore.OwnerOf).Distinct())
                owners.Add(owner);

            return owners;
        }
    }

    public VfsOrchestrationService(
        IConflictResolver                resolver,
        IHardlinkStateStore              stateStore,
        ILogService                      logService,
        IReadOnlyList<IVfsLifecycleHook>? vfsHooks = null,
        Func<string?, string?, IFileSystemDriver>? driverFactory = null,
        IDispositionApplier? dispositions = null,
        IOverwriteRegistry?  overwrites = null,
        IReadOnlyList<IDeployPathRewriter>? pathRewriters = null,
        IProfileService?     profiles = null,
        Action?              beforeMount = null)
    {
        _beforeMount     = beforeMount;
        _resolver        = resolver;
        _stateStore      = stateStore;
        _logService      = logService;
        _vfsHooks        = vfsHooks ?? [];
        _pathRewriters   = pathRewriters ?? [];
        _dispositions    = dispositions;
        _overwrites      = overwrites;
        _profiles        = profiles;
        _driverFactory   = driverFactory
            ?? ((target, backupRoot) =>
                    FileSystemFactory.CreateDriver(stateStore, target, logService.Log, backupRoot));
    }

    private void Collect(MountAftermath aftermath)
    {
        lock (_aftermath) _aftermath.Add(aftermath with { GameId = GameIdOf(aftermath.MountPoint) });
    }

    /// <summary>
    /// Which game a mount point was deployed for. Zero when nothing says — a mount point this
    /// session did not deploy and whose row named no game.
    /// </summary>
    private long GameIdOf(string mountPoint) => OwnerOfDeployed(mountPoint)?.GameId ?? 0;

    private MountOwner? OwnerOfDeployed(string mountPoint) =>
        _ownerByMountPoint.TryGetValue(mountPoint, out var owner) ? owner : _stateStore.OwnerOf(mountPoint);

    /// <summary>
    /// Carries out what the user decided in an earlier session, and leaves the rest for whoever can
    /// ask. Running here rather than in the window means a session ended by closing the app is
    /// tidied the same way as one ended by pressing Unmount.
    ///
    /// A game nobody named — a mount driven by something other than the window — decides nothing:
    /// the answers are the game's, and without one there is nothing to consult.
    /// </summary>
    private async Task ApplyDecisionsAsync()
    {
        List<MountAftermath> collected;
        lock (_aftermath)
        {
            collected = [.. _aftermath];
            _aftermath.Clear();
        }

        var (pending, captured) = await ApplyToAsync(collected, 0, null);

        CapturedWhileUnmounting = captured;
        PendingReview = pending;
    }

    /// <summary>
    /// Runs the memory over what is still pending, which is what turns answers just given in the
    /// review into files moved and deleted. What still has no answer stays pending.
    /// </summary>
    /// <param name="gameId">
    /// Whose decisions rule a mount that recorded no game. Any other is ruled by its own.
    /// </param>
    /// <param name="captureRoots">
    /// Where captures out of each mount point go, by resolved mount point path, for a mount that
    /// recorded no capture folder of its own, or whose profile no longer exists.
    /// </param>
    /// <returns>How many files were moved into a capture folder.</returns>
    public async Task<int> ApplyPendingAsync(
        long gameId, IReadOnlyDictionary<string, CaptureTarget>? captureRoots = null)
    {
        var (pending, captured) = await ApplyToAsync(PendingReview, gameId, captureRoots);
        PendingReview = pending;
        return captured;
    }

    private async Task<(IReadOnlyList<MountAftermath> Pending, int Captured)> ApplyToAsync(
        IReadOnlyList<MountAftermath> mounts, long gameId,
        IReadOnlyDictionary<string, CaptureTarget>? captureRoots)
    {
        if (_dispositions == null) return (mounts, 0);

        var pending    = new List<MountAftermath>();
        int capturedAll = 0;
        int notCapturedAll = 0;

        foreach (var mount in mounts)
        {
            long ruling = mount.GameId != 0 ? mount.GameId : gameId;
            if (ruling == 0)
            {
                pending.Add(mount);
                continue;
            }

            var (capture, ownerId, unseenProfile) = await CaptureFolderOfAsync(mount.MountPoint, captureRoots);

            var outcome = await _dispositions.ApplyAsync(
                ruling, mount.MountPoint, capture?.Root ?? "", mount.Appeared);

            int filled = outcome.Captured + outcome.CopiedOnly;

            if (capture is { } into && filled > 0)
            {
                if (_overwrites != null)
                    await _overwrites.RegisterAsync(ruling, into.Root, into.MountPointId, ownerId);

                if (unseenProfile is { } profileId)
                    await _profiles!.AddCaptureFolderAsync(profileId, into.Root, into.MountPointId);
            }

            capturedAll    += filled;
            notCapturedAll += outcome.NotCaptured;

            _stateStore.SaveUnanswered(mount.MountPoint, outcome.Undecided);

            if (outcome.Undecided.Count > 0)
                pending.Add(mount with { Appeared = outcome.Undecided });
        }

        NotCaptured = notCapturedAll;
        return (pending, capturedAll);
    }


    /// <summary>
    /// Where captures out of a mount point go: what was recorded for the mount, unless its profile is
    /// gone, else what was supplied. OwnerId is the profile the folder is for, zero when that cannot
    /// be told; UnseenProfile is set when the folder has to be added to that profile here, because
    /// its list is not on screen.
    /// </summary>
    private async Task<(CaptureTarget? Capture, long OwnerId, long? UnseenProfile)> CaptureFolderOfAsync(
        string mountPoint, IReadOnlyDictionary<string, CaptureTarget>? supplied)
    {
        var recorded = _captureRoots.TryGetValue(mountPoint, out var held)
            ? held
            : _stateStore.CaptureTargetOf(mountPoint);
        var deployedFor = OwnerOfDeployed(mountPoint);

        if (recorded is { } mine)
        {
            var target = new CaptureTarget(mine.Root, mine.MountPointId);

            if (_profiles == null || deployedFor is not { } owner) return (target, 0, null);

            var profile = (await _profiles.ListProfilesAsync(owner.GameId)).FirstOrDefault(
                p => owner.ProfileId != 0 ? p.Id == owner.ProfileId : p.Name == owner.ProfileName);

            if (profile != null)
            {
                bool onScreen = OpenProfile?.Invoke() is { } open && open.Matches(owner);
                return (target, profile.Id, onScreen ? null : profile.Id);
            }
        }

        if (supplied?.TryGetValue(mountPoint, out var fallback) != true) return (null, 0, null);

        var shown = OpenProfile?.Invoke();
        return (fallback, shown is { } s && s.GameId == deployedFor?.GameId ? s.ProfileId : 0, null);
    }

    public Task<string> CaptureFolderForAsync(string modsFolder, MountOwner owner, string mountPointId, bool unused = false) =>
        _profiles == null || _overwrites == null || owner.GameId == 0
            ? Task.FromResult(OverwriteFolder.PathFor(modsFolder, owner.ProfileName, mountPointId))
            : new CaptureFolderLookup(_profiles, _overwrites, _stateStore)
                .FindAsync(modsFolder, owner, mountPointId, unused);

    public IReadOnlyList<string> AdoptExistingMounts()
    {
        _adopted.Clear();
        _adopted.AddRange(_stateStore.StartedMounts());

        if (_adopted.Count > 0)
            _logService.Log($"Still mounted from an earlier session: {string.Join(", ", _adopted)}");

        return _adopted;
    }

    /// <summary>
    /// Takes the links of adopted mount points back out, and surveys what they leave behind. Same
    /// work an unmount does, driven from what was recorded rather than from a live
    /// <see cref="CatVirtualFileSystem"/>.
    /// </summary>
    private void RevertAdopted(IReadOnlyList<string> mountPoints, List<Exception> failures)
    {
        if (mountPoints.Count == 0) return;

        foreach (var mountPoint in mountPoints)
        {
            // Read before the revert, which clears the row they are read from.
            if (_stateStore.OwnerOf(mountPoint) is { } owner)
                _ownerByMountPoint[mountPoint] = owner;
            if (_stateStore.CaptureTargetOf(mountPoint) is { } capture)
                _captureRoots[mountPoint] = capture;

            var since  = _stateStore.MountStart(mountPoint);
            var names  = _stateStore.ExistingFiles(mountPoint);
            var driver = FileSystemFactory.CreateCrashRecoveryDriver(_stateStore, _logService.Log);
            try { driver.Recover(mountPoint); }
            catch (Exception ex)
            {
                _logService.LogError($"[VFS] Unmount of '{mountPoint}' failed", ex);
                failures.Add(ex);
                continue;
            }

            foreach (var path in driver.RevertedPaths) _recoveredPaths.Add(path);
            _recoveredEdits.AddRange(driver.EditedInPlace);

            if (driver.RevertedPaths.Count == 0)
                _logService.Log(
                    $"'{mountPoint}' was standing from an earlier session and no record of what was " +
                    $"deployed there survived. What is in it cannot be told apart from what CMM put " +
                    $"there, so it is not surveyed.");
            else if (since != null)
                _recovered.Add(new RevertedMount(
                    mountPoint, since.Value, driver.RewrittenGameFiles,
                    _stateStore.WorkingFolders(mountPoint), _stateStore.Unanswered(mountPoint), names));

            _adopted.Remove(mountPoint);
        }

        if (failures.Count > 0) return;

        EditedInPlace = [.. _recoveredEdits];

        foreach (var aftermath in MountSurvey.Run(_recovered, _recoveredPaths, _logService.Log))
            Collect(aftermath);

        _recovered.Clear();
        _recoveredPaths.Clear();
        _recoveredEdits.Clear();
    }

    public async Task<OperationResult> MountAsync(MountOptions options)
    {
        await _gate.WaitAsync();
        try { return await MountCoreAsync(options); }
        finally { _gate.Release(); }
    }

    public async Task<OperationResult> UnmountAsync(MountOwner? only = null)
    {
        await _gate.WaitAsync();
        try { return await UnmountCoreAsync(only); }
        finally { _gate.Release(); }
    }

    private static MountOwner OwnerOf(MountOptions options) =>
        new(options.GameId, options.ProfileName, options.ProfileId);

    private async Task<OperationResult> MountCoreAsync(MountOptions options)
    {
        var owner = OwnerOf(options);

        if (MountedOwners.Any(o => o?.Matches(owner) == true))
            return OperationResult.Failure("This game and profile are already mounted.");

        if (string.IsNullOrEmpty(options.GameFolderPath))
            return OperationResult.Failure("ERROR: No game folder path specified.");

        var deployment = new Deployment { Owner = owner, GameFolderPath = options.GameFolderPath };

        try
        {
            if (options.MountPoints.Count == 0)
                return OperationResult.Failure("ERROR: No mount points defined for this profile.");

            _beforeMount?.Invoke();
            var warnings = await AnnounceMountAsync(options);

            var planned = await PlanAsync(options);
            await Task.Run(() => Settle(planned, options));

            var alreadyThere = await Task.Run(() => NamesAlreadyThere(planned, options));

            _deployments.Add(deployment);
            await DeployAsync(planned, alreadyThere, deployment, owner);

            _logService.Log("Mounted.");
            return OperationResult.Success(warnings);
        }
        catch (Exception ex)
        {
            _logService.LogError("Mount failed", ex);

            try { await RevertAsync(deployment, []); }
            catch (Exception cleanupEx) { _logService.LogError("Rollback after failed mount", cleanupEx); }

            return OperationResult.Failure($"MOUNT ERROR: {ex.Message}", ex);
        }
    }

    /// <summary>Lets the plugins see the mount that is about to happen, then says so in the log.</summary>
    private async Task<IReadOnlyList<string>> AnnounceMountAsync(MountOptions options)
    {
        var mountInfo = new MountInfo
        {
            GameFolderPath     = options.GameFolderPath,
            ProfileId          = options.ProfileId,
            ActiveMods         = options.ActiveMods.Cast<IModInfo>().ToList(),
            GameId             = options.GameDefinitionId,
            GameExecutablePath = options.GameExecutablePath
        };
        foreach (var hook in _vfsHooks)
            await hook.OnBeforeMountAsync(mountInfo);

        foreach (var warning in mountInfo.Warnings)
            _logService.LogError(warning);

        _logService.Log($"Mounting {options.ActiveMods.Count} mod(s) → {options.GameFolderPath} " +
                        $"({options.MountPoints.Count} mount point(s))");
        return mountInfo.Warnings;
    }

    /// <summary>
    /// Works out what each mount point would receive, without touching the game folder. A mount
    /// point no active mod feeds is left out entirely.
    /// </summary>
    private async Task<List<PlannedMount>> PlanAsync(MountOptions options)
    {
        var planned     = new List<PlannedMount>();
        var mountPoints = options.MountPoints;

        var workingFolders = WorkingFoldersOf(options);

        foreach (var mp in mountPoints)
        {
            var modsForMp = options.ActiveMods
                .Where(m => MountPointMatches(m, mp, mountPoints[0]))
                .ToList();

            if (modsForMp.Count == 0) continue;

            string targetPath = ResolveMountPointPath(options.GameFolderPath, mp.Path);

            var vfs = new CatVirtualFileSystem(
                _resolver,
                _driverFactory(targetPath, BackupFolder.RootFor(options.GameFolderPath, mp.Id)));
            var owners = new Dictionary<string, Mod>(StringComparer.OrdinalIgnoreCase);
            var map = await Task.Run(
                () => vfs.BuildFileMap(targetPath, modsForMp, workingFolders, owners));

            planned.Add(new PlannedMount(mp, targetPath, vfs, map, modsForMp.Count, owners));

            if (options.OverwriteFolderPath.Length > 0)
                _captureRoots[targetPath] =
                    (await CaptureFolderForAsync(options.OverwriteFolderPath, OwnerOf(options), mp.Id), mp.Id);
            else
                _captureRoots.Remove(targetPath);

            _ownerByMountPoint[targetPath] = OwnerOf(options);

            _stateStore.RecordWorkingFolders(targetPath, workingFolders);
        }

        return planned;
    }

    private static List<string> WorkingFoldersOf(MountOptions options) =>
        options.WorkingFolders
            .Append(BackupFolder.RootOf(options.GameFolderPath))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
            .ToList();

    /// <summary>
    /// What each planned mount point holds, by target path. A mount point that cannot be listed is
    /// left out, and the failure logged.
    /// </summary>
    private Dictionary<string, IReadOnlyList<string>> NamesAlreadyThere(
        List<PlannedMount> planned, MountOptions options)
    {
        var workingFolders = WorkingFoldersOf(options);
        var deployed = _stateStore.Load(null)
            .SelectMany(e => new[] { e.DestPath, e.BackupPath })
            .OfType<string>()
            .ToList();

        var names = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        foreach (var p in planned)
        {
            try { names[p.Target] = MountScan.Names(p.Target, deployed, workingFolders); }
            catch (Exception ex)
            {
                _logService.LogError($"[VFS] Could not list '{p.Target}' before mounting", ex);
            }
        }

        return names;
    }

    /// <summary>Decides the fights inside the plan: case collisions, overlaps, and finally the plugins' renames.</summary>
    private void Settle(List<PlannedMount> planned, MountOptions options)
    {
        SettleCase(planned, options.GameFolderPath);
        SettleOverlaps(planned, options.ActiveMods);

        // Last, so a plugin renames the one file that survived rather than files that were about to
        // lose anyway.
        foreach (var p in planned)
            ApplyPathRewriters(p.Map, p.Owners, MountPrefix(p, options.GameFolderPath));
    }

    /// <summary>Puts the settled plan on disk, one mount point at a time, recording each as it lands.</summary>
    private async Task DeployAsync(
        List<PlannedMount> planned, IReadOnlyDictionary<string, IReadOnlyList<string>> alreadyThere,
        Deployment deployment, MountOwner owner)
    {
        foreach (var p in planned)
        {
            bool mounted = false;
            try
            {
                await Task.Run(() => p.Vfs.MountPrepared(p.Target, p.Map));
                mounted = true;
            }
            finally
            {
                bool stranded = !mounted && _stateStore.Load(p.Target).Count > 0;

                if (mounted || stranded) RecordMount(p.Target, owner, alreadyThere);
                if (stranded && !_adopted.Contains(p.Target)) _adopted.Add(p.Target);
            }

            deployment.Points.Add(p.Vfs);

            _logService.Log($"  [{p.Mp.Name}] → {p.Target} ({p.ModCount} mod(s), {p.Map.Count} file(s))");
        }
    }

    /// <summary>
    /// Writes what only this service knows about a mount. Call after the driver has begun it: the
    /// record these go into is the one the driver creates.
    /// </summary>
    private void RecordMount(
        string target, MountOwner owner, IReadOnlyDictionary<string, IReadOnlyList<string>> alreadyThere)
    {
        _stateStore.RecordOwner(target, owner);

        if (alreadyThere.TryGetValue(target, out var names))
            _stateStore.RecordExistingFiles(target, names);

        if (_captureRoots.TryGetValue(target, out var capture))
            _stateStore.RecordCaptureTarget(target, capture.Root, capture.MountPointId);
    }

    private async Task<OperationResult> UnmountCoreAsync(MountOwner? only)
    {
        var going = only == null
            ? _deployments.ToList()
            : _deployments.Where(d => d.Owner.Matches(only.Value)).ToList();

        var adopted = AdoptedFor(only);

        if (going.Count == 0 && adopted.Count == 0) return OperationResult.Success();

        try
        {
            var folders = going.Select(d => d.GameFolderPath).ToList();

            var failures = new List<Exception>();
            foreach (var deployment in going) await RevertAsync(deployment, failures);
            RevertAdopted(adopted, failures);
            if (failures.Count > 0) throw new AggregateException(failures);

            SurveyWhatCameDown();
            _logService.Log("Unmounted.");

            await ApplyDecisionsAsync();

            foreach (var hook in _vfsHooks)
                foreach (var folder in folders.DefaultIfEmpty(string.Empty))
                    await hook.OnAfterUnmountAsync(folder);

            return OperationResult.Success();
        }
        catch (Exception ex)
        {
            _logService.LogError("Unmount failed", ex);
            return OperationResult.Failure(UnmountFailure.Describe(ex), ex);
        }
    }

    /// <summary>
    /// Which adopted mount points answer to <paramref name="only"/>. Null takes all of them, and a
    /// mount that names no owner answers to nothing but that.
    /// </summary>
    private List<string> AdoptedFor(MountOwner? only) =>
        only == null
            ? _adopted.ToList()
            : _adopted.Where(mp => _stateStore.OwnerOf(mp) is { } by && by.Matches(only.Value)).ToList();

    /// <summary>
    /// Gives every physical destination a single owner, so no two mount points deploy to the same
    /// file. The winner is the higher-priority mod, which is the same rule that already settles
    /// conflicts within one mount point — the difference is that it now applies across them too.
    /// Losing entries are dropped from their map before anything reaches the disk.
    /// </summary>
    /// <summary>
    /// Makes the mount points agree on how each directory below the game folder is spelled.
    ///
    /// Each mount point resolves its mods on its own, so its keys are relative to its own target and
    /// cannot see the other's: a mod deployed at the game root writes <c>Data\textures\</c> while one
    /// deployed into Data writes <c>Textures\</c>, and on a case-sensitive filesystem those become
    /// two directories the game reads separately. Rebasing every key onto the game folder puts them
    /// in one namespace, where a shared registry can settle them.
    ///
    /// Directories already on disk are registered first, so the game's own spelling wins. The mount
    /// point paths come next: they are declared in the game's .toml and stable, unlike whichever mod
    /// happened to sort first.
    /// </summary>
    internal static void SettleCase(List<PlannedMount> planned, string gameFolderPath)
    {
        var registry = new PathCaseRegistry();

        foreach (var dir in EnumerateDirectoriesSafe(gameFolderPath))
            registry.CanonicalizeDirectory(RelativeKey(gameFolderPath, dir));

        foreach (var p in planned)
        {
            string prefix = registry.CanonicalizeDirectory(RelativeKey(gameFolderPath, p.Target));

            // Case-only rewrites never change length, so the prefix can be cut back off by size.
            int cut = prefix.Length == 0 ? 0 : prefix.Length + 1;

            // Sorted, so which mod settles a segment does not depend on hash order.
            foreach (var key in p.Map.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
            {
                string settled = registry.Canonicalize(
                    cut == 0 ? key : prefix + '\\' + key)[cut..];

                if (settled.Equals(key, StringComparison.Ordinal)) continue;

                // Remove before adding: the map compares keys case-insensitively, so assigning the
                // respelled key would update the value while keeping the old spelling.
                var source = p.Map[key];
                p.Map.Remove(key);
                p.Map[settled] = source;
            }
        }
    }

    /// <summary>
    /// One mount point resolved but not yet linked: where it goes, what it would deploy, and which
    /// mod won each of those files.
    /// </summary>
    internal sealed record PlannedMount(
        MountPointDef Mp,
        string Target,
        CatVirtualFileSystem Vfs,
        Dictionary<string, IFileSource> Map,
        int ModCount,
        Dictionary<string, Mod> Owners);

    /// <summary>
    /// What every path this mount deploys is spelled under in the namespace plugins are asked in:
    /// the mount's own path below the game folder, or <c>id:</c> when it lives somewhere else
    /// entirely. Empty for a mount at the game root.
    ///
    /// A colon cannot appear in a path segment, so the qualified form can never be read as a folder
    /// that happens to share the mount point's id.
    /// </summary>
    private static string MountPrefix(PlannedMount mount, string gameFolderPath)
    {
        string relative = RelativeKey(gameFolderPath, mount.Target);

        if (relative == ".." || relative.StartsWith(@"..\", StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
            return mount.Mp.Id + ":";

        return relative.Length == 0 ? "" : relative + "\\";
    }

    /// <summary>
    /// Lets plugins rename what a mount is about to deploy, in one namespace: the same file reached
    /// through two mount points would otherwise be two different questions.
    ///
    /// A rename onto a path the map already holds is refused, because the file standing there also
    /// has to be deployed. So is one that leaves <paramref name="prefix"/>, which this mount has no
    /// way to write to.
    /// </summary>
    private void ApplyPathRewriters(
        Dictionary<string, IFileSource> map, Dictionary<string, Mod> owners, string prefix)
    {
        if (_pathRewriters.Count == 0) return;

        foreach (var key in map.Keys.ToList())
        {
            if (!owners.TryGetValue(key, out var owner)) continue;

            foreach (var rewriter in _pathRewriters)
            {
                string? rewritten;
                try { rewritten = rewriter.Rewrite(prefix + key, owner); }
                catch (Exception ex)
                {
                    _logService.LogError(
                        $"Deploy path rewriter {rewriter.GetType().Name} failed on '{key}'", ex);
                    break;
                }

                if (string.IsNullOrWhiteSpace(rewritten)) continue;

                string target = rewritten.Replace('/', '\\').Trim('\\');
                if (target.Length == 0 || map.Comparer.Equals(target, prefix + key)) break;

                if (prefix.Length > 0 && !target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    _logService.LogError(
                        $"Deploy path rewriter wanted '{prefix + key}' deployed as '{target}', " +
                        $"outside this mount point. Deploying where it is.");
                    break;
                }

                target = target[prefix.Length..];
                if (map.ContainsKey(target))
                {
                    _logService.LogError(
                        $"Deploy path rewriter wanted '{key}' deployed as '{target}', which is " +
                        $"already taken. Deploying under its own name.");
                    break;
                }

                map[target] = map[key];
                map.Remove(key);
                break;
            }
        }
    }

    private static string RelativeKey(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        return relative == "." ? "" : relative.Replace('/', '\\').Trim('\\');
    }

    private static IEnumerable<string> EnumerateDirectoriesSafe(string root)
    {
        try { return Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories); }
        catch { return Enumerable.Empty<string>(); }
    }

    private void SettleOverlaps(List<PlannedMount> planned, IReadOnlyList<Mod> activeMods)
    {
        if (planned.Count < 2) return;

        var comparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var owners = new Dictionary<string, (int Index, string Key, int Priority)>(comparer);
        var drops  = new List<(int Index, string Key, string Dest, string WinnerMp)>();
        var priorities = new ModPriorityIndex(activeMods);

        for (int i = 0; i < planned.Count; i++)
        {
            foreach (var (key, source) in planned[i].Map)
            {
                string dest = Path.GetFullPath(Path.Combine(
                    planned[i].Target, key.Replace('\\', Path.DirectorySeparatorChar)));

                if (source is PhysicalFileSource pfs && comparer.Equals(Normalize(pfs.FilePath), dest))
                    continue;

                int priority = priorities.Of(source);

                if (!owners.TryGetValue(dest, out var held))
                {
                    owners[dest] = (i, key, priority);
                    continue;
                }

                if (priority > held.Priority)
                {
                    drops.Add((held.Index, held.Key, dest, planned[i].Mp.Name));
                    owners[dest] = (i, key, priority);
                }
                else
                {
                    drops.Add((i, key, dest, planned[held.Index].Mp.Name));
                }
            }
        }

        foreach (var (index, key, dest, winner) in drops)
        {
            planned[index].Map.Remove(key);
            _logService.Log(
                $"[VFS] '{dest}' is claimed by two mount points; [{winner}] wins on mod priority, " +
                $"[{planned[index].Mp.Name}] drops '{key}'.");
        }

        if (drops.Count > 0)
            _logService.Log($"[VFS] Settled {drops.Count} overlapping file(s) between mount points.");
    }

    /// <summary>Windows paths carry a \\?\ prefix from PhysicalFileSource; strip it to compare.</summary>
    private static string Normalize(string path)
        => path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;

    /// <summary>
    /// Answers "which mod does this file belong to, and at what priority?" by walking the file's
    /// parent directories.
    ///
    /// Build it once and probe it per file: it costs one path normalization per mod up front, in
    /// place of one per mod per file.
    /// </summary>
    internal sealed class ModPriorityIndex
    {
        private readonly Dictionary<string, int> _byRoot;

        public ModPriorityIndex(IReadOnlyList<Mod> activeMods)
        {
            _byRoot = new Dictionary<string, int>(SimpleConflictResolver.PathComparer);

            foreach (var mod in activeMods)
            {
                if (string.IsNullOrEmpty(mod.ModRootPath)) continue;

                string root;
                try { root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(mod.ModRootPath)); }
                catch { continue; }

                if (!_byRoot.TryGetValue(root, out int held) || mod.Priority > held)
                    _byRoot[root] = mod.Priority;
            }
        }

        /// <returns>int.MinValue when no mod claims the file, so a real mod always outranks it.</returns>
        public int Of(IFileSource source)
        {
            if (source is not PhysicalFileSource pfs) return int.MinValue;
            if (_byRoot.Count == 0) return int.MinValue;

            string? dir;
            try { dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Normalize(pfs.FilePath))); }
            catch { return int.MinValue; }

            int best = int.MinValue;
            while (!string.IsNullOrEmpty(dir))
            {
                if (_byRoot.TryGetValue(dir, out int priority) && priority > best) best = priority;
                dir = Path.GetDirectoryName(dir);
            }

            return best;
        }
    }

    internal static bool MountPointMatches(Mod mod, MountPointDef mp, MountPointDef defaultMp)
    {
        if (string.IsNullOrEmpty(mod.MountPointId))
            return mp == defaultMp;
        return string.Equals(mod.MountPointId, mp.Id, StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveMountPointPath(string gameFolder, string mpPath)
        => MountPointDef.Resolve(mpPath, gameFolder);

    /// <summary>
    /// What came down and has not been surveyed yet, pooled across every deployment and adopted
    /// mount point of one unmount.
    ///
    /// Pooled because mount points nest: a game root and its Data folder are two of them over one
    /// tree, and a survey run per mount point reports the other's links as somebody's leftovers.
    /// </summary>
    private readonly List<CatVirtualFileSystem>      _cameDown         = new();
    private readonly Dictionary<string, MountRecord> _cameDownRecorded = new(StringComparer.Ordinal);

    private sealed record MountRecord(DateTime Since, IReadOnlyList<string>? AlreadyThere);

    /// <summary>
    /// Takes one deployment's links out, mount point by mount point, and leaves what came down for
    /// the survey. Mount points that could not be reverted stay in the deployment: forgetting them
    /// is what once made a failed unmount look like a successful one.
    /// </summary>
    /// <param name="failures">Receives what stopped each mount point that stayed.</param>
    private async Task RevertAsync(Deployment deployment, List<Exception> failures)
    {
        var stillMounted = new List<CatVirtualFileSystem>();

        // Read before the first revert: clearing a mount point's entries also drops the record of
        // when it started and what it held, and the survey needs both to tell what the session added
        // from what was already there.
        foreach (var vfs in deployment.Points)
        {
            var mp = vfs.MountPoint;
            if (mp == null) continue;
            var since = _stateStore.MountStart(mp);
            if (since != null)
                _cameDownRecorded[mp] = new MountRecord(since.Value, _stateStore.ExistingFiles(mp));
        }

        foreach (var vfs in deployment.Points)
        {
            bool reverted = await Task.Run(async () =>
            {
                int retries = 3;
                while (true)
                {
                    try
                    {
                        vfs.Unmount();
                        vfs.Dispose();
                        return true;
                    }
                    catch (UnrevertedFilesException ex) when (retries > 1)
                    {
                        _logService.Log($"[VFS] {ex.Files.Count} file(s) could not be put back yet " +
                                        $"('{ex.Files[0].RelPath}': {ex.Files[0].Reason}). Trying again...");
                        await Task.Delay(1000);
                        retries--;
                    }
                    catch (Exception ex)
                    {
                        _logService.LogError("[VFS] Unmount failed", ex);
                        failures.Add(ex);
                        return false;
                    }
                }
            });

            if (reverted) _cameDown.Add(vfs);
            else          stillMounted.Add(vfs);
        }

        deployment.Points.Clear();
        deployment.Points.AddRange(stillMounted);

        if (stillMounted.Count == 0) _deployments.Remove(deployment);
    }

    /// <summary>
    /// Asks what is left in the folders everything that just came down was deployed into.
    ///
    /// Nothing is asked while a mount point is still deployed: its files are sitting in a folder
    /// about to be walked, and there is no answer worth giving about a folder half of which has not
    /// been put back yet, which is why a failed unmount stops before getting here.
    /// </summary>
    private void SurveyWhatCameDown()
    {
        if (_cameDown.Count > 0) SurveyReverted(_cameDown, _cameDownRecorded);

        _cameDown.Clear();
        _cameDownRecorded.Clear();
    }

    /// <summary>
    /// Asks what is left in the folders the given mounts were deployed into, pooling what all of
    /// them took out so no mount point's links are mistaken for somebody else's files.
    /// </summary>
    private void SurveyReverted(
        IReadOnlyList<CatVirtualFileSystem> reverted, IReadOnlyDictionary<string, MountRecord> recorded)
    {
        var mounts = new List<RevertedMount>();
        var ours   = new HashSet<string>();
        var edited = new List<string>();

        foreach (var vfs in reverted)
        {
            foreach (var path in vfs.Driver.RevertedPaths) ours.Add(path);
            edited.AddRange(vfs.Driver.EditedInPlace);

            var mp = vfs.Driver.RevertedMountPoint ?? vfs.MountPoint;
            if (mp != null && recorded.TryGetValue(mp, out var record))
                mounts.Add(new RevertedMount(
                    mp, record.Since, vfs.Driver.RewrittenGameFiles,
                    _stateStore.WorkingFolders(mp), _stateStore.Unanswered(mp), record.AlreadyThere));
        }

        EditedInPlace = edited;

        if (mounts.Count == 0) return;

        foreach (var aftermath in MountSurvey.Run(mounts, ours, _logService.Log))
            Collect(aftermath);
    }
}
