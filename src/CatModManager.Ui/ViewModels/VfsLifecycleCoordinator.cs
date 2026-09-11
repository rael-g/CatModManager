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

    [ObservableProperty] private bool _isVfsMounted;
    [ObservableProperty] private string _statusMessage = "Ready";

    public string MountButtonText  => IsVfsMounted ? "Unmount" : "Mount";
    public string MountButtonIcon  => IsVfsMounted ? "◉" : "○";
    public IBrush MountButtonColor => IsVfsMounted ? _mountedBrush : _unmountedBrush;

    public string SafeSwapStatusText  => IsVfsMounted ? "Safe Swap: Active" : "Safe Swap: Standby";
    public IBrush SafeSwapStatusColor => IsVfsMounted ? _mountedBrush : _unmountedBrush;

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
        OnPropertyChanged(nameof(SafeSwapStatusText));
        OnPropertyChanged(nameof(SafeSwapStatusColor));
    }

    [RelayCommand]
    public async Task ToggleMount()
    {
        var res = await ToggleMountInternal();
        if (!res.IsSuccess) StatusMessage = res.ErrorMessage;
    }

    public async Task<OperationResult> ToggleMountInternal()
    {
        if (IsVfsMounted)
        {
            StatusMessage = "Unmounting...";
            var res = await _vfsOrchestrator.UnmountAsync();
            if (res.IsSuccess)
            {
                IsVfsMounted = false;
                StatusMessage = "Unmounted successfully.";
                await ReviewWhatAppearedAsync();
            }
            return res;
        }
        else
        {
            var config = _gameConfigProvider();
            var modList = _modListProvider();

            if (config.ActiveGameSupport == null) return OperationResult.Failure("No game selected.");
            if (string.IsNullOrEmpty(config.BaseFolderPath)) return OperationResult.Failure("Game folder not set.");

            StatusMessage = "Mounting Virtual File System...";
            _syncSessionState();
            
            var res = await _vfsOrchestrator.MountAsync(new MountOptions
            {
                GameFolderPath = config.BaseFolderPath,
                ActiveMods     = modList.AllMods.Where(m => m.IsEnabled && m.IsUsable).ToList(),
                MountPoints    = config.EffectiveMountPoints.ToList(),
                WorkingFolders = new List<string> { config.ModsFolderPath ?? "", config.DownloadsFolderPath ?? "" },
                GameId              = _currentGameId?.Invoke() ?? 0,
                OverwriteFolderPath = _overwriteRoot?.Invoke() ?? "",
                ProfileName         = _profileName?.Invoke() ?? "",
            });
            
            if (res.IsSuccess)
            {
                IsVfsMounted = true;
                StatusMessage = "VFS Mounted & Safe Swap Active.";
            }
            return res;
        }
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
