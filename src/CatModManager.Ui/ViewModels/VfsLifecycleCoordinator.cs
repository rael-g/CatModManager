using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Theme;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Ui.ViewModels;

public partial class VfsLifecycleCoordinator : ObservableObject
{
    private readonly IVfsOrchestrationService _vfsOrchestrator;
    private readonly ILogService              _logService;
    private readonly Func<GameConfigViewModel> _gameConfigProvider;
    private readonly Func<ModLibrary>   _libraryProvider;
    private readonly Action                   _syncSessionState;

    private readonly IFileDecisionMemory? _decisions;
    private readonly Func<long>?          _currentGameId;
    private readonly Func<string>?        _overwriteRoot;
    private readonly Func<string>?        _profileName;
    private readonly Func<long>?        _currentProfileId;

    /// <summary>
    /// Shows the user what the session left in the game folder and records what they answer. Wired by
    /// the window, because a mount ended by closing the app has nowhere to show it — and what is left
    /// unanswered is left alone, so there is nothing lost by not asking.
    /// </summary>
    public Func<OverwriteReviewRequest, Task>? ReviewAppearedFiles { get; set; }

    /// <summary>
    /// Called when capturing put a file in a folder the mods list does not know about yet. Wired to
    /// whatever rescanning the mods folder does, which is what the user had to reach for by hand.
    ///
    /// Given the capture folders of the profile that is open, which are the ones its list may take
    /// in: a scan on its own cannot tell them from those of every other profile. A capture for
    /// another profile goes into that profile's list, not through here.
    /// </summary>
    public Func<IReadOnlyCollection<string>, Task>? ModsChangedOnDisk { get; set; }

    [ObservableProperty] private string _statusMessage = "Ready";

    /// <summary>The game and profile on screen, which is what Mount would put up.</summary>
    private MountOwner CurrentOwner =>
        new(_currentGameId?.Invoke() ?? 0, _profileName?.Invoke() ?? "", _currentProfileId?.Invoke() ?? 0);

    /// <summary>
    /// Whether what is on screen is what is mounted.
    ///
    /// Read rather than held, because "mounted" is not one flag any more: another game can be
    /// standing while this one is not, and the button has to offer Mount for this one rather than
    /// Unmount for that one.
    /// </summary>
    public bool IsVfsMounted => _vfsOrchestrator.MountedOwners.Any(IsOnScreen);

    /// <summary>Whether any profile of the game on screen is mounted.</summary>
    public bool IsGameMounted => _vfsOrchestrator.MountedOwners.Any(o => o?.GameId == CurrentOwner.GameId);

    private bool IsOnScreen(MountOwner? owner) => owner?.Matches(CurrentOwner) == true;

    /// <summary>
    /// Says the mounted state may have changed. Called after mounting and unmounting, and by
    /// whoever switches the game or profile — the answer depends on what is on screen, and nothing
    /// here can see that happen.
    /// </summary>
    public void RefreshMountState()
    {
        OnPropertyChanged(nameof(IsVfsMounted));
        OnPropertyChanged(nameof(MountStatusText));
        OnPropertyChanged(nameof(MountStatusColor));
    }


    public string MountStatusText  => IsVfsMounted ? "Mounted" : "Not mounted";
    public IBrush MountStatusColor => IsVfsMounted ? _mountedBrush : _unmountedBrush;

    private static readonly IBrush _mountedBrush = CmmPalette.Brushes.StatusActive;
    private static readonly IBrush _unmountedBrush = CmmPalette.Brushes.TextSubtle;

    public VfsLifecycleCoordinator(
        IVfsOrchestrationService vfsOrchestrator,
        ILogService logService,
        Func<GameConfigViewModel> gameConfigProvider,
        Func<ModLibrary> libraryProvider,
        Action syncSessionState,
        IFileDecisionMemory? decisions = null,
        Func<long>? currentGameId = null,
        Func<string>? overwriteRoot = null,
        Func<string>? profileName = null,
        Func<long>? currentProfileId = null)
    {
        _vfsOrchestrator = vfsOrchestrator;
        _logService = logService;
        _gameConfigProvider = gameConfigProvider;
        _libraryProvider = libraryProvider;
        _syncSessionState = syncSessionState;
        _decisions = decisions;
        _currentGameId = currentGameId;
        _overwriteRoot = overwriteRoot;
        _profileName = profileName;
        _currentProfileId = currentProfileId;
        _vfsOrchestrator.OpenProfile = () => CurrentOwner;
    }

    /// <summary>
    /// Asks whether to take the mount down before the app closes, given what is mounted. Wired by
    /// the window, because the answer is the user's and only the window can ask for it. Not wired
    /// means not asked, and not asked means the mount stays — closing the app is not an instruction
    /// to undo it.
    /// </summary>
    public Func<string, Task<bool>>? ConfirmUnmountOnClose { get; set; }

    /// <summary>
    /// Asked when the unmount on closing did not finish, with what was left behind. True closes
    /// anyway; false keeps the window open. Not wired means the window closes.
    /// </summary>
    public Func<string, Task<bool>>? ConfirmCloseAfterFailedUnmount { get; set; }

    private const string LeftMounted = "Left mounted as it was.";

    /// <summary>What unmounting now would go without, or null. Wired where the plugins are.</summary>
    public Func<string?>? WhatUnmountingGoesWithout { get; set; }

    /// <summary>Asks whether to unmount all the same. Wired by the window.</summary>
    public Func<string, Task<bool>>? ConfirmUnmountWithout { get; set; }

    private async Task<bool> GoAheadAsync() =>
        WhatUnmountingGoesWithout?.Invoke() is not { } missing
        || ConfirmUnmountWithout == null
        || await ConfirmUnmountWithout(missing);

    /// <summary>Shows the user a problem they have to act on. Wired by the window.</summary>
    public Func<string, string, Task>? Tell { get; set; }

    /// <summary>
    /// Takes the mount down on the way out, if that is what the user says.
    ///
    /// What is left unanswered about the game folder is not reviewed here: the window is closing,
    /// and a question asked now is one asked into a disappearing app. It waits, which is what makes
    /// it survive a session that ended badly as well. What the unmount captured by itself does
    /// enter the list here, because no later start adopts it.
    /// </summary>
    /// <param name="whatIsMounted">The game and profile, named for the question.</param>
    /// <returns>False when the user chose to keep the window open.</returns>
    public async Task<bool> CloseOutAsync(string whatIsMounted)
    {
        if (ConfirmUnmountOnClose == null) return true;

        // "Is anything mounted?" is asked inside the queue, after whatever is running has finished.
        // Asked outside it, a mount still deploying answers no, and the app walks out on it: the
        // window goes without asking anything, the mount finishes into a dead process, and the next
        // session finds the game folder full of files nobody took down.
        return await OneAtATimeAsync(async () =>
        {
            if (!IsVfsMounted) return true;
            if (!await ConfirmUnmountOnClose(whatIsMounted)) return true;
            if (!await GoAheadAsync()) return true;

            var roots = await CaptureRootsBeforeUnmountingAsync();
            var res = await _vfsOrchestrator.UnmountAsync();
            RefreshMountState();
            if (res.IsSuccess)
            {
                Ownership.Released();
                try { await ListCapturedAsync(_vfsOrchestrator.CapturedWhileUnmounting, roots ?? await CaptureRootsAsync()); }
                catch (Exception ex) { _logService.LogError("[VFS] Could not list what closing captured", ex); }
                await SayWhatWasNotCapturedAsync();
                return true;
            }

            _logService.LogError($"[VFS] Could not unmount while closing: {res.ErrorMessage}");
            return ConfirmCloseAfterFailedUnmount == null
                || await ConfirmCloseAfterFailedUnmount(res.ErrorMessage ?? "");
        });
    }

    /// <summary>
    /// Takes charge of a mount that was already standing when the app opened, without touching it.
    /// Nobody is left to give up a hold on it, so it is the user's — only Unmount takes it out.
    /// </summary>
    public void AdoptWhatIsAlreadyMounted()
    {
        var adopted = _vfsOrchestrator.AdoptExistingMounts();
        if (adopted.Count == 0) return;

        RefreshMountState();
        Ownership.TakenByTheUser();
        StatusMessage = "Still mounted from an earlier session.";
    }

    /// <summary>
    /// Who the mount belongs to. A launch releasing its hold does not take down a mount the user
    /// asked for, and the Unmount button ends every hold at once.
    /// </summary>
    public MountOwnership Ownership { get; } = new();

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Runs one change of the mounted state at a time, and makes the next one read the state it is
    /// left in.
    ///
    /// The unmount that follows a tool closing runs on its own, unwatched. Without this a Launch
    /// pressed while it is running asks "is it mounted?", is told yes because the teardown has not
    /// finished, takes that as nothing to do — and the game starts on a mount that is going away.
    /// </summary>
    private async Task<T> OneAtATimeAsync<T>(Func<Task<T>> change)
    {
        await _gate.WaitAsync();
        try { return await change(); }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Puts the open game and profile up, and makes the mount the user's: it stays until it is
    /// unmounted, even when a launch put it up first.
    /// </summary>
    public Task<OperationResult> MountAsync() => OneAtATimeAsync(async () =>
    {
        var mounted = IsVfsMounted ? OperationResult.Success() : await MountNowAsync();
        if (mounted.IsSuccess) Ownership.TakenByTheUser();
        return mounted;
    });

    /// <summary>Takes the open game and profile down, whatever was relying on it.</summary>
    public async Task<OperationResult> UnmountAsync()
    {
        var res = await OneAtATimeAsync(async () =>
        {
            if (!IsVfsMounted) return OperationResult.Success();
            if (!await GoAheadAsync()) return OperationResult.Failure(LeftMounted);

            var down = await UnmountNowAsync(CurrentOwner);
            if (down.IsSuccess) Ownership.Released();
            return down;
        });
        if (res.IsSuccess || res.ErrorMessage == LeftMounted) return res;

        if (Tell == null)
        {
            StatusMessage = res.ErrorMessage ?? "";
            return res;
        }

        StatusMessage = "Unmount did not finish.";
        await Tell("Unmount did not finish", res.ErrorMessage ?? "");
        return res;
    }

    /// <summary>
    /// Asks whether to take down a mount that belongs to something other than what is being
    /// launched. Wired by the window. Not wired means the launch is refused rather than run against
    /// the wrong files.
    /// </summary>
    public Func<string, Task<bool>>? ConfirmSwitchingMount { get; set; }

    /// <summary>
    /// Puts the mount up for something about to run, and records that it is relying on it. Mounting
    /// for a launch does not make the mount the user's.
    /// </summary>
    public Task<MountHold> HoldForLaunchAsync() => OneAtATimeAsync(async () =>
    {
        IReadOnlyList<string>? warnings = null;
        if (!IsVfsMounted)
        {
            var res = await MountNowAsync();
            if (!res.IsSuccess) return MountHold.Failed(res);
            warnings = res.Warnings;
        }

        return MountHold.Taken(Ownership.HeldForALaunch()) with { Warnings = warnings };
    });

    /// <summary>
    /// Clears the way for a mount, by asking about whatever is standing that is not it.
    ///
    /// More than one game can be mounted at once — two games are two folders and share nothing. We
    /// do not allow it anyway: mounted files a mod manager is not showing you are files you will
    /// find out about from the game, and two profiles of one game over the same folder is worse
    /// still. That is a rule and not a limit, which is why it reads as a question here rather than
    /// as a refusal further down.
    ///
    /// Saying no cancels the mount, and a launch that needed it fails with it.
    /// </summary>
    /// <returns>Failure when the way is not clear, and the mount must not go ahead.</returns>
    private async Task<OperationResult> ClearTheWayAsync()
    {
        if (WhatElseIsMounted() is not { } mounted) return OperationResult.Success();

        if (ConfirmSwitchingMount == null)
            return OperationResult.Failure($"{mounted} Unmount it first.");

        if (!await ConfirmSwitchingMount(mounted) || !await GoAheadAsync())
            return OperationResult.Failure(LeftMounted);

        var down = await UnmountNowAsync(WhatElseIsMountedOwner());
        if (down.IsSuccess) Ownership.Released();
        return down;
    }

    /// <summary>
    /// What is mounted that is not what is open now, said the way the question shows it — otherwise
    /// null.
    ///
    /// A mount that names no game is in that group: it was left by a version that did not record
    /// one, and a mount that cannot say what it is for cannot be taken to be for this. Asking once
    /// ends it, because whatever is mounted next records itself.
    /// </summary>
    private string? WhatElseIsMounted()
    {
        var owner = WhatElseIsMountedOwner();

        if (owner == null)
            return _vfsOrchestrator.IsMounted && !IsVfsMounted
                ? "Something is mounted, and this version cannot tell what it was mounted for."
                : null;

        if (owner.Value.GameId != CurrentOwner.GameId)
            return $"Another game is mounted, with the profile '{owner.Value.ProfileName}'.";

        return $"This game is mounted with the profile '{owner.Value.ProfileName}'.";
    }

    /// <summary>
    /// Whose the mount in the way is, or null when nothing is in the way <em>or</em> when what is
    /// in the way cannot name itself. <see cref="WhatElseIsMounted"/> tells those two apart; here
    /// they mean the same thing, because null is also how the unmount is told "all of them".
    /// </summary>
    private MountOwner? WhatElseIsMountedOwner() =>
        _vfsOrchestrator.MountedOwners.FirstOrDefault(o => !IsOnScreen(o));

    /// <summary>
    /// Gives up a hold taken by <see cref="HoldForLaunchAsync"/>, and unmounts when that was the
    /// last one and the mount is not the user's.
    /// </summary>
    public Task<OperationResult> ReleaseAfterLaunchAsync(MountHold hold) => OneAtATimeAsync(async () =>
    {
        if (!Ownership.ReleasedByALaunch(hold.Token)) return OperationResult.Success();
        if (!IsVfsMounted) return OperationResult.Success();
        if (!await GoAheadAsync())
        {
            Ownership.TakenByTheUser();
            return OperationResult.Success();
        }

        return await UnmountNowAsync(CurrentOwner);
    });

    private async Task<OperationResult> UnmountNowAsync(MountOwner? only = null)
    {
        StatusMessage = "Unmounting...";
        var roots = await CaptureRootsBeforeUnmountingAsync();
        var res = await _vfsOrchestrator.UnmountAsync(only);
        RefreshMountState();
        if (res.IsSuccess)
        {
            StatusMessage = "Unmounted successfully.";
            await ReviewAsync(roots);
            await SayWhatWasNotCapturedAsync();
        }
        return res;
    }

    private async Task SayWhatWasNotCapturedAsync()
    {
        if (_vfsOrchestrator.NotCaptured is not (> 0 and var left)) return;

        StatusMessage = $"{left} file(s) could not be captured and are still in the game folder.";
        if (Tell != null) await Tell("Not everything was captured", StatusMessage);
    }

    private async Task<OperationResult> MountNowAsync()
    {
        // Before anything is resolved: the rule is about what is standing, and asking after a map
        // of tens of thousands of files has been built is asking late.
        var clear = await ClearTheWayAsync();
        if (!clear.IsSuccess) return clear;

        var config = _gameConfigProvider();
        var library = _libraryProvider();

        if (config.ActiveGameSupport == null) return OperationResult.Failure("No game selected.");
        if (string.IsNullOrEmpty(config.BaseFolderPath)) return OperationResult.Failure("Game folder not set.");

        StatusMessage = "Mounting Virtual File System...";
        _syncSessionState();

        var owner = CurrentOwner;

        var res = await _vfsOrchestrator.MountAsync(new MountOptions
        {
            GameFolderPath     = config.BaseFolderPath,
            GameDefinitionId   = config.ActiveGameSupport?.GameId,
            GameExecutablePath = config.GameExecutablePath,
            ActiveMods     = library.AllMods.Where(m => m.IsEnabled && m.IsUsable).ToList(),
            MountPoints    = config.EffectiveMountPoints.ToList(),
            WorkingFolders = new List<string> { config.ModsFolderPath ?? "", config.DownloadsFolderPath ?? "" },
            GameId              = owner.GameId,
            OverwriteFolderPath = _overwriteRoot?.Invoke() ?? "",
            ProfileName         = owner.ProfileName,
            ProfileId           = owner.ProfileId,
        });

        RefreshMountState();

        if (res.IsSuccess) StatusMessage = string.Join(' ', res.Warnings.Prepend("Mounted."));
        else if (IsVfsMounted) Ownership.TakenByTheUser();

        return res;
    }

    /// <summary>
    /// Asks about what the session left and nobody had ruled on, then applies the answers. Silent
    /// when there is nothing left to ask, which is what a settled setup looks like.
    /// </summary>
    public async Task ReviewWhatAppearedAsync()
    {
        await ReviewAsync(null);
        await SayWhatWasNotCapturedAsync();
    }

    private async Task ReviewAsync(Dictionary<string, CaptureTarget>? rootsBeforeUnmounting)
    {
        NameWhatWasEditedInPlace();

        if (ReviewAppearedFiles == null || _decisions == null) return;

        long onScreen = _currentGameId?.Invoke() ?? 0;
        if (onScreen == 0 && !_vfsOrchestrator.PendingReview.Any(m => m.GameId != 0)) return;

        var captureRoots = rootsBeforeUnmounting ?? await CaptureRootsAsync();

        int captured = _vfsOrchestrator.CapturedWhileUnmounting
                     + await _vfsOrchestrator.ApplyPendingAsync(onScreen, captureRoots);

        var pending = _vfsOrchestrator.PendingReview;
        if (pending.Count > 0)
        {
            foreach (var mount in pending)
            {
                long gameId = mount.GameId != 0 ? mount.GameId : onScreen;
                if (gameId == 0) continue;

                await ReviewAppearedFiles(new OverwriteReviewRequest(
                    mount.Appeared, mount.MountPoint, gameId, _decisions, mount.RewrittenGameFiles));
            }

            captured += await _vfsOrchestrator.ApplyPendingAsync(onScreen, captureRoots);
        }

        await ListCapturedAsync(captured, captureRoots);
    }

    private Task ListCapturedAsync(int captured, Dictionary<string, CaptureTarget> captureRoots) =>
        captured > 0 && ModsChangedOnDisk != null
            ? ModsChangedOnDisk(captureRoots.Values.Select(t => t.Root).ToList())
            : Task.CompletedTask;

    /// <summary>
    /// Says which mod is carrying an edit the game wrote through its deployed file.
    ///
    /// The deploy map that knew who provided each path died with the mount, so the provider is asked
    /// again the way the mount asked it: the enabled mod highest in the list that has the file. Only
    /// the handful of paths actually written to are looked up.
    ///
    /// Naming the mod is the whole use of knowing: what the user does with this is reinstall one mod
    /// rather than wonder which of two hundred is dirty.
    /// </summary>
    private void NameWhatWasEditedInPlace()
    {
        var edited = _vfsOrchestrator.EditedInPlace;
        if (edited.Count == 0) return;

        var mods = _libraryProvider().AllMods
                       .Where(m => m.IsEnabled && m.IsUsable)
                       .OrderByDescending(m => m.Priority)
                       .ToList();

        foreach (var relPath in edited)
        {
            var owner = mods.FirstOrDefault(
                m => System.IO.File.Exists(System.IO.Path.Combine(m.ModRootPath, relPath)));

            _logService.Log(
                $"[VFS] '{relPath}' was written to while it was deployed, so the copy in " +
                $"{(owner == null ? "the mod that provided it" : $"'{owner.Name}'")} is no longer " +
                $"what it shipped. Reinstall it to get that file back.");
        }
    }

    /// <summary>
    /// Where captures out of each mount point would go for the profile that is open now, which is
    /// what a mount that recorded no capture folder falls back to.
    /// </summary>
    private async Task<Dictionary<string, CaptureTarget>> CaptureRootsAsync()
    {
        var roots  = new Dictionary<string, CaptureTarget>(StringComparer.Ordinal);
        var config = _gameConfigProvider();

        string modsFolder = _overwriteRoot?.Invoke() ?? "";
        if (modsFolder.Length == 0) return roots;

        string profile = _profileName?.Invoke() ?? "Default";

        var owner = CurrentOwner with { ProfileName = profile };

        foreach (var mp in config.EffectiveMountPoints)
            roots[mp.ResolveAbsolute(config.BaseFolderPath)] = new CaptureTarget(
                await _vfsOrchestrator.CaptureFolderForAsync(modsFolder, owner, mp.Id), mp.Id);

        return roots;
    }

    /// <summary>
    /// Asked while the mount still records its folders, which is what tells the open profile's own
    /// folder apart once another profile's holding the plain name was renamed or deleted. Null when
    /// it cannot be told, which does not stand in the way of the unmount.
    /// </summary>
    private async Task<Dictionary<string, CaptureTarget>?> CaptureRootsBeforeUnmountingAsync()
    {
        try { return await CaptureRootsAsync(); }
        catch (Exception ex)
        {
            _logService.LogError("[VFS] Could not look up the capture folders", ex);
            return null;
        }
    }
}
