using System;
using System.Collections.Generic;
using System.Linq;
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
    private readonly Func<ModListViewModel>   _modListProvider;
    private readonly Action                   _syncSessionState;

    private readonly IFileDecisionMemory? _decisions;
    private readonly Func<long>?          _currentGameId;
    private readonly Func<string>?        _overwriteRoot;
    private readonly Func<string>?        _profileName;

    /// <summary>
    /// Shows the user what the session left in the game folder and records what they answer. Wired by
    /// the window, because a mount ended by closing the app has nowhere to show it — and what is left
    /// unanswered is left alone, so there is nothing lost by not asking.
    /// </summary>
    public Func<OverwriteReviewRequest, Task>? ReviewAppearedFiles { get; set; }

    /// <summary>
    /// Called when capturing put a file in a folder the mods list does not know about yet. Wired to
    /// whatever rescanning the mods folder does, which is what the user had to reach for by hand.
    /// </summary>
    public Func<Task>? ModsChangedOnDisk { get; set; }

    /// <summary>
    /// What this session mounted, when it was this session that mounted it. Held rather than read
    /// back because the answer is exact here and a guess there: a mount made before the game and
    /// profile were recorded says nothing about itself.
    /// </summary>
    private MountOwner? _mountedHere;

    [ObservableProperty] private bool _isVfsMounted;
    [ObservableProperty] private string _statusMessage = "Ready";

    public string MountButtonText  => IsVfsMounted ? "Unmount" : "Mount";
    public string MountButtonIcon  => IsVfsMounted ? "◉" : "○";
    public IBrush MountButtonColor => IsVfsMounted ? _mountedBrush : _unmountedBrush;

    public string MountStatusText  => IsVfsMounted ? "Mounted" : "Not mounted";
    public IBrush MountStatusColor => IsVfsMounted ? _mountedBrush : _unmountedBrush;

    private static readonly IBrush _mountedBrush = CmmPalette.Brushes.StatusActive;
    private static readonly IBrush _unmountedBrush = CmmPalette.Brushes.TextSubtle;

    public VfsLifecycleCoordinator(
        IVfsOrchestrationService vfsOrchestrator,
        ILogService logService,
        Func<GameConfigViewModel> gameConfigProvider,
        Func<ModListViewModel> modListProvider,
        Action syncSessionState,
        IFileDecisionMemory? decisions = null,
        Func<long>? currentGameId = null,
        Func<string>? overwriteRoot = null,
        Func<string>? profileName = null)
    {
        _vfsOrchestrator = vfsOrchestrator;
        _logService = logService;
        _gameConfigProvider = gameConfigProvider;
        _modListProvider = modListProvider;
        _syncSessionState = syncSessionState;
        _decisions = decisions;
        _currentGameId = currentGameId;
        _overwriteRoot = overwriteRoot;
        _profileName = profileName;
    }

    partial void OnIsVfsMountedChanged(bool value)
    {
        OnPropertyChanged(nameof(MountButtonText));
        OnPropertyChanged(nameof(MountButtonIcon));
        OnPropertyChanged(nameof(MountButtonColor));
        OnPropertyChanged(nameof(MountStatusText));
        OnPropertyChanged(nameof(MountStatusColor));
    }

    /// <summary>
    /// Asks whether to take the mount down before the app closes, given what is mounted. Wired by
    /// the window, because the answer is the user's and only the window can ask for it. Not wired
    /// means not asked, and not asked means the mount stays — closing the app is not an instruction
    /// to undo it.
    /// </summary>
    public Func<string, Task<bool>>? ConfirmUnmountOnClose { get; set; }

    /// <summary>
    /// Takes the mount down on the way out, if that is what the user says.
    ///
    /// What is left unanswered about the game folder is not reviewed here: the window is closing,
    /// and a question asked now is one asked into a disappearing app. It waits, which is what makes
    /// it survive a session that ended badly as well.
    /// </summary>
    /// <param name="whatIsMounted">The game and profile, named for the question.</param>
    public async Task CloseOutAsync(string whatIsMounted)
    {
        if (!IsVfsMounted || ConfirmUnmountOnClose == null) return;
        if (!await ConfirmUnmountOnClose(whatIsMounted)) return;

        var res = await _vfsOrchestrator.UnmountAsync();
        if (res.IsSuccess)
        {
            IsVfsMounted = false;
            _mountedHere = null;
            Ownership.Released();
        }
        else _logService.LogError($"[VFS] Could not unmount while closing: {res.ErrorMessage}");
    }

    /// <summary>
    /// Takes charge of a mount that was already standing when the app opened, without touching it.
    /// Nobody is left to give up a hold on it, so it is the user's — only Unmount takes it out.
    /// </summary>
    public void AdoptWhatIsAlreadyMounted()
    {
        var adopted = _vfsOrchestrator.AdoptExistingMounts();
        if (adopted.Count == 0) return;

        IsVfsMounted = true;
        Ownership.TakenByTheUser();
        StatusMessage = "Still mounted from an earlier session.";
    }

    /// <summary>
    /// Who the mount belongs to. A launch releasing its hold does not take down a mount the user
    /// asked for, and the Unmount button ends every hold at once.
    /// </summary>
    public MountOwnership Ownership { get; } = new();

    [RelayCommand]
    public async Task ToggleMount()
    {
        var res = await ToggleMountInternal();
        if (!res.IsSuccess) StatusMessage = res.ErrorMessage;
    }

    /// <summary>
    /// The Mount / Unmount button. Mounting here makes the mount the user's, and unmounting here is
    /// the last word — whatever is still holding it loses the hold.
    /// </summary>
    public async Task<OperationResult> ToggleMountInternal()
    {
        if (IsVfsMounted)
        {
            var res = await UnmountNowAsync();
            if (res.IsSuccess) Ownership.Released();
            return res;
        }

        var mounted = await MountNowAsync();
        if (mounted.IsSuccess) Ownership.TakenByTheUser();
        return mounted;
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
    ///
    /// A mount already standing for something else is not reused: it is the wrong files, and
    /// running against them is worse than not running. The user is asked, and cancelling cancels
    /// the launch rather than the mount.
    /// </summary>
    public async Task<OperationResult> HoldForLaunchAsync()
    {
        if (IsVfsMounted && WhatElseIsMounted() is { } mounted)
        {
            if (ConfirmSwitchingMount == null)
                return OperationResult.Failure($"{mounted} Unmount it first.");

            if (!await ConfirmSwitchingMount(mounted))
                return OperationResult.Failure("Left mounted as it was.");

            var down = await UnmountNowAsync();
            if (!down.IsSuccess) return down;
            Ownership.Released();
        }

        if (!IsVfsMounted)
        {
            var res = await MountNowAsync();
            if (!res.IsSuccess) return res;
        }

        Ownership.HeldForALaunch();
        return OperationResult.Success();
    }

    /// <summary>
    /// What is mounted, when it is not what is open now — otherwise null.
    ///
    /// A mount that names no game is in that group: it was left by a version that did not record
    /// one, and a mount that cannot say what it is for cannot be taken to be for this. Asking once
    /// ends it, because whatever is mounted next records itself.
    /// </summary>
    private string? WhatElseIsMounted()
    {
        // What this session put up is known exactly; only a mount it did not make has to be read
        // back out of what was recorded.
        var owner = _mountedHere ?? _vfsOrchestrator.MountedOwners.FirstOrDefault();
        if (owner == null)
            return "Something is mounted, and this version cannot tell what it was mounted for.";

        long   gameId  = _currentGameId?.Invoke() ?? 0;
        string profile = _profileName?.Invoke() ?? "";

        if (owner.Value.GameId != gameId)
            return $"Another game is mounted, with the profile '{owner.Value.ProfileName}'.";

        if (!string.Equals(owner.Value.ProfileName, profile, StringComparison.Ordinal))
            return $"This game is mounted with the profile '{owner.Value.ProfileName}'.";

        return null;
    }

    /// <summary>
    /// Gives up a hold taken by <see cref="HoldForLaunchAsync"/>, and unmounts when that was the
    /// last one and the mount is not the user's.
    /// </summary>
    public async Task<OperationResult> ReleaseAfterLaunchAsync()
    {
        if (!Ownership.ReleasedByALaunch()) return OperationResult.Success();
        if (!IsVfsMounted) return OperationResult.Success();

        return await UnmountNowAsync();
    }

    private async Task<OperationResult> UnmountNowAsync()
    {
        StatusMessage = "Unmounting...";
        var res = await _vfsOrchestrator.UnmountAsync();
        if (res.IsSuccess)
        {
            IsVfsMounted = false;
            _mountedHere = null;
            StatusMessage = "Unmounted successfully.";
            await ReviewWhatAppearedAsync();
        }
        return res;
    }

    private async Task<OperationResult> MountNowAsync()
    {
        var config = _gameConfigProvider();
        var modList = _modListProvider();

        if (config.ActiveGameSupport == null) return OperationResult.Failure("No game selected.");
        if (string.IsNullOrEmpty(config.BaseFolderPath)) return OperationResult.Failure("Game folder not set.");

        StatusMessage = "Mounting Virtual File System...";
        _syncSessionState();

        var owner = new MountOwner(_currentGameId?.Invoke() ?? 0, _profileName?.Invoke() ?? "");

        var res = await _vfsOrchestrator.MountAsync(new MountOptions
        {
            GameFolderPath = config.BaseFolderPath,
            ActiveMods     = modList.AllMods.Where(m => m.IsEnabled && m.IsUsable).ToList(),
            MountPoints    = config.EffectiveMountPoints.ToList(),
            WorkingFolders = new List<string> { config.ModsFolderPath ?? "", config.DownloadsFolderPath ?? "" },
            GameId              = owner.GameId,
            OverwriteFolderPath = _overwriteRoot?.Invoke() ?? "",
            ProfileName         = owner.ProfileName,
        });

        if (res.IsSuccess)
        {
            IsVfsMounted = true;
            _mountedHere = owner;
            StatusMessage = "Mounted.";
        }
        return res;
    }

    /// <summary>
    /// Asks about what the session left and nobody had ruled on, then applies the answers. Silent
    /// when there is nothing left to ask, which is what a settled setup looks like.
    /// </summary>
    public async Task ReviewWhatAppearedAsync()
    {
        if (ReviewAppearedFiles == null || _decisions == null) return;

        long gameId = _currentGameId?.Invoke() ?? 0;
        if (gameId == 0) return;

        var captureRoots = CaptureRoots();

        // First, in case this is what a crashed session left: it was held without being applied,
        // because at recovery time nobody could say which game the answers belonged to. On the
        // unmount path this settles nothing new and costs a pass over an empty list.
        int captured = await _vfsOrchestrator.ApplyPendingAsync(gameId, captureRoots);

        var pending = _vfsOrchestrator.PendingReview;
        if (pending.Count > 0)
        {
            foreach (var mount in pending)
                await ReviewAppearedFiles(new OverwriteReviewRequest(
                    mount.Appeared, mount.MountPoint, gameId, _decisions, mount.RewrittenGameFiles));

            captured += await _vfsOrchestrator.ApplyPendingAsync(gameId, captureRoots);
        }

        // A capture folder holding its first file is a mod that did not exist a moment ago. Nothing
        // else notices: the folder is created on disk and registered in the database, and the list
        // on screen is built from neither until something asks it to look again.
        if (captured > 0 && ModsChangedOnDisk != null) await ModsChangedOnDisk();
    }

    /// <summary>
    /// Where captures out of each mount point would go, worked out from the profile that is open
    /// now. What a crashed session left is reviewed before anything is mounted, so nothing else has
    /// resolved these yet.
    /// </summary>
    private Dictionary<string, CaptureTarget> CaptureRoots()
    {
        var roots  = new Dictionary<string, CaptureTarget>(StringComparer.Ordinal);
        var config = _gameConfigProvider();

        string modsFolder = _overwriteRoot?.Invoke() ?? "";
        if (modsFolder.Length == 0) return roots;

        string profile = _profileName?.Invoke() ?? "Default";

        foreach (var mp in config.EffectiveMountPoints)
            roots[mp.ResolveAbsolute(config.BaseFolderPath)] =
                new CaptureTarget(OverwriteFolder.PathFor(modsFolder, profile, mp.Id), mp.Id);

        return roots;
    }
}
