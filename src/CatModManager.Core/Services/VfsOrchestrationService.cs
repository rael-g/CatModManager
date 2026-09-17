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
    /// Mount points found already standing when the app opened. They have no
    /// <see cref="CatVirtualFileSystem"/> behind them — nothing in this process deployed them — so
    /// taking them down is driven from what was recorded.
    /// </summary>
    private readonly List<string> _adopted = new();

    /// <summary>
    /// Where captures out of each mounted target are kept, by resolved target path, along with the
    /// mount point the folder belongs to.
    /// </summary>
    private readonly Dictionary<string, (string Root, string MountPointId)> _captureRoots = new();

    /// <summary>
    /// Which game each mount point was deployed for, by resolved target path.
    ///
    /// The answers about what a session left belong to the game whose folder it was — so with more
    /// than one deployment standing, a single current game is the wrong thing to apply them against.
    /// </summary>
    private readonly Dictionary<string, long> _gameIdByMountPoint = new(StringComparer.Ordinal);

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

    public bool IsMounted => _adopted.Count > 0 || AllPoints.Any(v => v.IsMounted);

    public IReadOnlyList<MountOwner?> MountedOwners
    {
        get
        {
            var owners = new List<MountOwner?>();

            foreach (var deployment in _deployments)
                if (deployment.Points.Count > 0) owners.Add(deployment.Owner);

            // Distinct: an adopted mount is a list of mount points, and every one of them carries
            // the same owner. A null among them is one mount that cannot name itself, not one per
            // folder it was deployed into.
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
        IReadOnlyList<IDeployPathRewriter>? pathRewriters = null)
    {
        _resolver        = resolver;
        _stateStore      = stateStore;
        _logService      = logService;
        _vfsHooks        = vfsHooks ?? [];
        _pathRewriters   = pathRewriters ?? [];
        _dispositions    = dispositions;
        _overwrites      = overwrites;
        _driverFactory   = driverFactory
            ?? ((target, backupRoot) =>
                    FileSystemFactory.CreateDriver(stateStore, target, logService.Log, backupRoot));
    }

    private void Collect(MountAftermath aftermath)
    {
        lock (_aftermath) _aftermath.Add(aftermath);
    }

    /// <summary>
    /// Which game a mount point was deployed for. Zero when nothing says — a mount point this
    /// session did not deploy and whose row named no game — which leaves its answers unapplied
    /// rather than applied against the wrong memory.
    /// </summary>
    private long GameIdOf(string mountPoint) =>
        _gameIdByMountPoint.TryGetValue(mountPoint, out var id) ? id
            : _stateStore.OwnerOf(mountPoint)?.GameId ?? 0;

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

        // Applied against the game each mount point was deployed for, rather than against one
        // current game: what a session left in a folder is that folder's game's to answer for, and
        // with more than one deployment standing there is no single current game to speak for them.
        var pending = new List<MountAftermath>();

        foreach (var group in collected.GroupBy(m => GameIdOf(m.MountPoint)))
        {
            var (stillPending, _) = await ApplyToAsync([.. group], group.Key, null);
            pending.AddRange(stillPending);
        }

        PendingReview = pending;
    }

    /// <summary>
    /// Runs the memory over what is still pending, which is what turns answers just given in the
    /// review into files moved and deleted. What still has no answer stays pending.
    /// </summary>
    /// <param name="captureRoots">
    /// Where captures out of each mount point go, by resolved mount point path, for pending that
    /// this instance did not mount — what a crashed session left is reviewed before anything is
    /// mounted, so the folders it would capture into are not in hand yet.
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
        if (_dispositions == null || gameId == 0) return (mounts, 0);

        var pending    = new List<MountAftermath>();
        int capturedAll = 0;

        foreach (var mount in mounts)
        {
            bool known = _captureRoots.TryGetValue(mount.MountPoint, out var capture);

            // A mount this session adopted rather than made: the folder it captures into was
            // resolved by the session that mounted it, and is the profile's that was mounted.
            if (!known && _stateStore.CaptureTargetOf(mount.MountPoint) is { } recorded)
            {
                capture = recorded;
                known   = true;
            }

            // What the caller knows beats what a past mount left here: a folder resolved now is
            // resolved against the profile that is open now.
            if (captureRoots?.TryGetValue(mount.MountPoint, out var supplied) == true)
            {
                capture = (supplied.Root, supplied.MountPointId);
                known   = true;
            }

            var outcome = await _dispositions.ApplyAsync(
                gameId, mount.MountPoint, known ? capture.Root : "", mount.Appeared);

            // Only once a file is actually in it: the folder appears in the mods library the moment
            // it holds something, and a row registered before that is a mod pointing at nothing.
            if (known && outcome.Captured > 0 && _overwrites != null)
                await _overwrites.RegisterAsync(gameId, capture.Root, capture.MountPointId);

            capturedAll += outcome.Captured;

            // Written every time, emptied included: this is what makes "rows left blank are asked
            // about again" true across a restart, and what stops an answered row coming back.
            _stateStore.SaveUnanswered(mount.MountPoint, outcome.Undecided);

            if (outcome.Undecided.Count > 0)
                pending.Add(mount with { Appeared = outcome.Undecided });
        }

        return (pending, capturedAll);
    }


    public IReadOnlyList<string> AdoptExistingMounts()
    {
        _adopted.Clear();
        _adopted.AddRange(_stateStore.StartedMounts());

        if (_adopted.Count > 0)
            _logService.Log($"Still mounted from an earlier session: {string.Join(", ", _adopted)}");

        return _adopted;
    }

    /// <summary>
    /// Takes the links of mount points this instance did not deploy back out, and surveys what they
    /// leave behind. Same work an unmount does, driven from what was recorded rather than from a
    /// live <see cref="CatVirtualFileSystem"/> — which is all that separates a mount adopted from an
    /// earlier session from one made in this one.
    /// </summary>
    private void RevertAdopted(IReadOnlyList<string> mountPoints)
    {
        if (mountPoints.Count == 0) return;

        // One driver per mount point, because a revert that cannot name the folder it is clearing
        // cannot survey it either. Reverted first, all of them, then surveyed together: these mount
        // points nest just as much as a live session's do.
        var reverted = new List<RevertedMount>();
        var ours     = new HashSet<string>();

        foreach (var mountPoint in mountPoints)
        {
            // Read before the revert, which clears the row it is read from.
            if (_stateStore.OwnerOf(mountPoint) is { } owner)
                _gameIdByMountPoint[mountPoint] = owner.GameId;

            var since  = _stateStore.MountStart(mountPoint);
            var driver = FileSystemFactory.CreateCrashRecoveryDriver(_stateStore, _logService.Log);
            driver.Recover(mountPoint);

            foreach (var path in driver.RevertedPaths) ours.Add(path);
            if (since != null)
                reverted.Add(new RevertedMount(
                    mountPoint, since.Value, driver.RewrittenGameFiles,
                    _stateStore.WorkingFolders(mountPoint), _stateStore.Unanswered(mountPoint)));

            _adopted.Remove(mountPoint);
        }

        foreach (var aftermath in MountSurvey.Run(reverted, ours, _logService.Log))
            Collect(aftermath);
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

    private async Task<OperationResult> MountCoreAsync(MountOptions options)
    {
        var owner = new MountOwner(options.GameId, options.ProfileName);

        // The only mount this refuses is one already standing: deploying the same files over
        // themselves has nothing to mean. Whether a *different* game may be mounted alongside is a
        // rule, and it is kept where rules can be argued with rather than here.
        if (MountedOwners.Contains(owner))
            return OperationResult.Failure("This game and profile are already mounted.");

        if (string.IsNullOrEmpty(options.GameFolderPath))
            return OperationResult.Failure("ERROR: No game folder path specified.");

        var deployment = new Deployment { Owner = owner, GameFolderPath = options.GameFolderPath };

        try
        {
            string overwriteRoot = options.OverwriteFolderPath;

            var mountPoints = options.MountPoints;
            if (mountPoints.Count == 0)
                return OperationResult.Failure("ERROR: No mount points defined for this profile.");

            var mountInfo = new MountInfo
            {
                GameFolderPath = options.GameFolderPath,
                ActiveMods     = options.ActiveMods.Cast<IModInfo>().ToList()
            };
            foreach (var hook in _vfsHooks)
                await hook.OnBeforeMountAsync(mountInfo);

            _logService.Log($"Mounting {options.ActiveMods.Count} mod(s) → {options.GameFolderPath} ({mountPoints.Count} mount point(s))");

            // Every mount point is resolved to its map first, and nothing is linked until all of
            // them are settled against each other. Mount points overlap by design — a "Game Root"
            // with Path "" contains a "Data" with Path "Data" — so the same physical file can be
            // claimed by two of them. Deploying them independently meant each set the other's link
            // aside as if it were the game's original, and on unmount a mod file was restored into
            // the game folder in the original's place.
            var planned = new List<PlannedMount>();

            var workingFolders = options.WorkingFolders
                .Append(BackupFolder.RootOf(options.GameFolderPath))
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
                .ToList();

            foreach (var mp in mountPoints)
            {
                // Mods with no MountPointId go to the first (default) mount point.
                var modsForMp = options.ActiveMods
                    .Where(m => MountPointMatches(m, mp, mountPoints[0]))
                    .ToList();

                if (modsForMp.Count == 0) continue;

                string targetPath = ResolveMountPointPath(options.GameFolderPath, mp.Path);

                // The driver depends on where we are deploying: a game on NTFS cannot take the
                // FUSE overlay, so the factory needs the resolved target, not just the platform.
                var vfs = new CatVirtualFileSystem(
                    _resolver,
                    _driverFactory(targetPath, BackupFolder.RootFor(options.GameFolderPath, mp.Id)));
                var owners = new Dictionary<string, Mod>(StringComparer.OrdinalIgnoreCase);
                var map = await Task.Run(
                    () => vfs.BuildFileMap(targetPath, modsForMp, workingFolders, owners));

                planned.Add(new PlannedMount(mp, targetPath, vfs, map, modsForMp.Count, owners));

                // Recorded here because this is where a mount point id and the folder it resolved to
                // are both in hand. What appears in that folder comes back knowing where it belongs.
                if (overwriteRoot.Length > 0)
                    _captureRoots[targetPath] =
                        (OverwriteFolder.PathFor(overwriteRoot, options.ProfileName, mp.Id), mp.Id);

                _gameIdByMountPoint[targetPath] = options.GameId;

                // Recorded against the mount point, not held in memory: crash recovery runs before
                // any game is open and would otherwise survey with no idea which folders are ours.
                _stateStore.RecordWorkingFolders(targetPath, workingFolders);
            }

            // Off the calling thread like the map building above, and for the same reason: settling
            // the case walks the whole game folder from disk, and settling the overlaps sorts every
            // key of every map. Left here, both ran wherever MountAsync was awaited from.
            await Task.Run(() =>
            {
                SettleCase(planned, options.GameFolderPath);
                SettleOverlaps(planned, options.ActiveMods);

                // Last, so a plugin renames the one file that survived rather than files that were
                // about to lose anyway.
                foreach (var p in planned)
                    ApplyPathRewriters(p.Map, p.Owners,
                                       RelativeKey(options.GameFolderPath, p.Target));
            });

            _deployments.Add(deployment);

            foreach (var p in planned)
            {
                await Task.Run(() => p.Vfs.MountPrepared(p.Target, p.Map));
                deployment.Points.Add(p.Vfs);

                // After mounting, not before: the row these write into is the one the driver creates
                // when the mount begins.
                _stateStore.RecordOwner(p.Target, owner);

                if (_captureRoots.TryGetValue(p.Target, out var capture))
                    _stateStore.RecordCaptureTarget(p.Target, capture.Root, capture.MountPointId);

                _logService.Log($"  [{p.Mp.Name}] → {p.Target} ({p.ModCount} mod(s), {p.Map.Count} file(s))");
            }

            _logService.Log("Mounted.");
            return OperationResult.Success();
        }
        catch (Exception ex)
        {
            // Logged as well as returned: the status bar loses the message when the app closes, and
            // never carries the stack trace that says where the mount failed.
            _logService.LogError("Mount failed", ex);

            // Only what this mount got as far as deploying. Rolling back everything would take down
            // whatever else was standing, which had nothing to do with the failure.
            try { await RevertAsync(deployment); }
            catch (Exception cleanupEx) { _logService.LogError("Rollback after failed mount", cleanupEx); }

            return OperationResult.Failure($"MOUNT ERROR: {ex.Message}", ex);
        }
    }

    private async Task<OperationResult> UnmountCoreAsync(MountOwner? only)
    {
        var going = only == null
            ? _deployments.ToList()
            : _deployments.Where(d => d.Owner == only.Value).ToList();

        var adopted = AdoptedFor(only);

        if (going.Count == 0 && adopted.Count == 0) return OperationResult.Success();

        try
        {
            var folders = going.Select(d => d.GameFolderPath).ToList();

            foreach (var deployment in going) await RevertAsync(deployment);
            RevertAdopted(adopted);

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
            return OperationResult.Failure($"UNMOUNT ERROR: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Which adopted mount points answer to <paramref name="only"/>. Null takes all of them, and a
    /// mount that names no owner answers to nothing but that.
    /// </summary>
    private List<string> AdoptedFor(MountOwner? only) =>
        only == null
            ? _adopted.ToList()
            : _adopted.Where(mp => _stateStore.OwnerOf(mp) == only.Value).ToList();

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
    /// Lets plugins rename what a mount is about to deploy, in paths relative to the game folder:
    /// the same file reached through two mount points would otherwise be two different questions.
    ///
    /// A rename onto a path the map already holds is refused, because the file standing there also
    /// has to be deployed. So is one that leaves <paramref name="mountPrefix"/>, which this mount
    /// has no way to write to.
    /// </summary>
    private void ApplyPathRewriters(
        Dictionary<string, IFileSource> map, Dictionary<string, Mod> owners, string mountPrefix)
    {
        if (_pathRewriters.Count == 0) return;

        string prefix = mountPrefix.Length == 0 ? "" : mountPrefix + "\\";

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

        // absolute destination → (which map holds it, under which key, at which mod priority)
        var owners = new Dictionary<string, (int Index, string Key, int Priority)>(comparer);
        var drops  = new List<(int Index, string Key, string Dest, string WinnerMp)>();
        var priorities = new ModPriorityIndex(activeMods);

        for (int i = 0; i < planned.Count; i++)
        {
            foreach (var (key, source) in planned[i].Map)
            {
                string dest = Path.GetFullPath(Path.Combine(
                    planned[i].Target, key.Replace('\\', Path.DirectorySeparatorChar)));

                // A file already sitting at its own destination is the game's own, which the driver
                // skips anyway. Letting it claim ownership would let an untouched game file beat a
                // real mod from another mount point and silently drop it.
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

            // The whole chain, not the first hit: mod roots can nest, and the winner is the highest
            // priority among them rather than the one closest to the file.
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
    private readonly List<CatVirtualFileSystem>   _cameDown          = new();
    private readonly Dictionary<string, DateTime> _cameDownStartedAt = new(StringComparer.Ordinal);

    /// <summary>
    /// Takes one deployment's links out, mount point by mount point, and leaves what came down for
    /// the survey. Mount points that could not be reverted stay in the deployment: forgetting them
    /// is what once made a failed unmount look like a successful one.
    /// </summary>
    /// <exception cref="IOException">When any mount point could not be reverted.</exception>
    private async Task RevertAsync(Deployment deployment)
    {
        var stillMounted = new List<CatVirtualFileSystem>();
        Exception? firstFailure = null;

        // Read before the first revert: clearing a mount point's entries also drops the record of
        // when it started, and the survey needs that instant to tell what the session left from what
        // was already there.
        foreach (var vfs in deployment.Points)
        {
            var mp = vfs.MountPoint;
            if (mp == null) continue;
            var since = _stateStore.MountStart(mp);
            if (since != null) _cameDownStartedAt[mp] = since.Value;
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
                    catch (IOException) when (retries > 1)
                    {
                        _logService.Log("[VFS] Files locked, retrying unmount...");
                        await Task.Delay(1000);
                        retries--;
                    }
                    catch (Exception ex)
                    {
                        _logService.LogError("[VFS] Unmount failed", ex);
                        firstFailure ??= ex;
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
        else
            throw new IOException(
                $"{stillMounted.Count} mount point(s) could not be reverted: {firstFailure?.Message}",
                firstFailure);
    }

    /// <summary>
    /// Asks what is left in the folders everything that just came down was deployed into.
    ///
    /// Nothing is asked while a mount point is still deployed: its files are sitting in a folder
    /// about to be walked, and there is no answer worth giving about a folder half of which has not
    /// been put back yet. That is what the revert throwing guarantees — it never gets here.
    /// </summary>
    private void SurveyWhatCameDown()
    {
        if (_cameDown.Count > 0) SurveyReverted(_cameDown, _cameDownStartedAt);

        _cameDown.Clear();
        _cameDownStartedAt.Clear();
    }

    /// <summary>
    /// Asks what is left in the folders the given mounts were deployed into, pooling what all of
    /// them took out so no mount point's links are mistaken for somebody else's files.
    /// </summary>
    private void SurveyReverted(
        IReadOnlyList<CatVirtualFileSystem> reverted, IReadOnlyDictionary<string, DateTime> startedAt)
    {
        var mounts = new List<RevertedMount>();
        var ours   = new HashSet<string>();

        foreach (var vfs in reverted)
        {
            foreach (var path in vfs.Driver.RevertedPaths) ours.Add(path);

            var mp = vfs.Driver.RevertedMountPoint ?? vfs.MountPoint;
            if (mp != null && startedAt.TryGetValue(mp, out var since))
                mounts.Add(new RevertedMount(
                    mp, since, vfs.Driver.RewrittenGameFiles,
                    _stateStore.WorkingFolders(mp), _stateStore.Unanswered(mp)));
        }

        if (mounts.Count == 0) return;

        foreach (var aftermath in MountSurvey.Run(mounts, ours, _logService.Log))
            Collect(aftermath);
    }
}
