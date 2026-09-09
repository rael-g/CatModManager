using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;

namespace CatModManager.Ui.ViewModels;

public partial class ModInstallationCoordinator : ObservableObject
{
    private readonly IModManagementService _modManagementService;
    private readonly IModScanner           _modScanner;
    private readonly IFileService          _fileService;
    private readonly ILogService           _logService;
    private readonly AppSessionState       _sessionState;
    private readonly UiExtensionHost?      _uiExtensionHost;
    private readonly Func<GameConfigViewModel> _gameConfigProvider;
    private readonly Func<ModListViewModel>   _modListProvider;
    private readonly Action<Mod, string>      _onModInstalled;

    [ObservableProperty] private bool _isInstalling;
    [ObservableProperty] private string _statusMessage = "Ready";

    private readonly List<Task> _activeInstallTasks = new();

    /// <summary>
    /// How many mods may be extracting at once. Two, not one: extraction alternates between CPU and
    /// disk, so a second one fills the gaps, while a third mostly buys more peak memory. The
    /// downloader caps itself at three the same way.
    /// </summary>
    private static readonly SemaphoreSlim _concurrentInstalls = new(2, 2);

    public double TotalInstallProgress
    {
        get
        {
            var installing = _modListProvider().AllMods.Where(m => m.IsInstalling).ToList();
            if (installing.Count == 0) return 0;
            return installing.Average(m => m.InstallProgress);
        }
    }

    public bool IsTotalProgressIndeterminate => IsInstalling && TotalInstallProgress <= 0;

    public ModInstallationCoordinator(
        IModManagementService modManagementService,
        IModScanner modScanner,
        IFileService fileService,
        ILogService logService,
        AppSessionState sessionState,
        UiExtensionHost? uiExtensionHost,
        Func<GameConfigViewModel> gameConfigProvider,
        Func<ModListViewModel> modListProvider,
        Action<Mod, string> onModInstalled)
    {
        _modManagementService = modManagementService;
        _modScanner = modScanner;
        _fileService = fileService;
        _logService = logService;
        _sessionState = sessionState;
        _uiExtensionHost = uiExtensionHost;
        _gameConfigProvider = gameConfigProvider;
        _modListProvider = modListProvider;
        _onModInstalled = onModInstalled;
    }

    /// <summary>
    /// The name a mod gets from where it came from.
    ///
    /// Two things go wrong if this is just GetFileNameWithoutExtension. A folder picked on Linux
    /// comes back with a trailing separator, and that function returns empty for "/mods/MyMod/" —
    /// the mod installed with a blank name. And a folder is not a file: "Better Combat v1.2" has no
    /// extension to strip, so stripping one leaves "Better Combat v1".
    /// </summary>
    internal static string DeriveModName(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return "Mod";

        string trimmed = Path.TrimEndingDirectorySeparator(sourcePath.Trim());

        string name = Directory.Exists(trimmed)
            ? Path.GetFileName(trimmed)
            : Path.GetFileNameWithoutExtension(trimmed);

        // Nothing sensible left — a filesystem root, say. Better a placeholder than a blank row.
        return string.IsNullOrWhiteSpace(name) ? "Mod" : name;
    }

    public async Task InstallModAtMountPointAsync(string sourcePath, string? mountPointId)
    {
        var config = _gameConfigProvider();
        var modList = _modListProvider();

        if (string.IsNullOrEmpty(config.ModsFolderPath))
        {
            StatusMessage = "Error: Mods folder not set in Game Config.";
            return;
        }

        string targetBaseDir = config.ModsFolderPath;
        var mountPoint = config.EffectiveMountPoints.FirstOrDefault(mp => mp.Id == mountPointId) 
                         ?? config.EffectiveMountPoints.FirstOrDefault();
        
        string baseName = DeriveModName(sourcePath);
        var existingMod = modList.AllMods.FirstOrDefault(m => 
            string.Equals(Path.GetFileName(m.ModRootPath), baseName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(m.Name, baseName, StringComparison.OrdinalIgnoreCase));

        Mod targetMod;
        bool isUpdate = existingMod != null;

        if (isUpdate)
        {
            targetMod = existingMod!;
            targetMod.IsInstalling = true;
            targetMod.InstallProgress = 0;
            // Retrying is how a failed row gets cleared; it stays marked if this attempt fails too.
            targetMod.InstallError = null;
        }
        else
        {
            targetMod = new Mod(baseName, sourcePath, modList.AllMods.Count + 1)
            {
                IsInstalling = true,
                InstallProgress = 0,
                // null means "use the default mount point" everywhere else (MountPointMatches,
                // the picker, the display name lookup). Writing a literal "Default" here instead
                // made the mod match no mount point at all on any game whose ids differ — KOTOR
                // ("override"), Skyrim/Starfield ("data"/"root") — so it silently never mounted.
                MountPointId = mountPoint?.Id,
                Category = "Uncategorized"
            };

            _sessionState.NotifyModInstalled(targetMod, sourcePath);

            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => {
                modList.AllMods.Insert(0, targetMod);
                modList.RebuildDisplayedMods();
            });
        }

        var cts = new CancellationTokenSource();
        targetMod.SetInstallCancellationTokenSource(cts);

        StatusMessage = $"Installing {targetMod.Name}...";
        IsInstalling = true;

        // Released in the outer finally rather than next to the extraction: there are early returns
        // between acquiring it and finishing, and each one would otherwise leak a slot until the
        // limit was exhausted and installs stopped starting at all.
        bool holdsInstallSlot = false;

        try
        {
            var progress = new Progress<double>(p => {
                targetMod.InstallProgress = p;
                OnPropertyChanged(nameof(TotalInstallProgress));
            });
            string installedPath = string.Empty;

            // Extraction is the expensive part — CPU, disk, and a decompression dictionary that can
            // run to hundreds of megabytes per archive. Nothing bounded this before: finishing three
            // downloads at once started three extractions at once, on top of whatever was already
            // running. The row is already in the list by now, so waiting here reads as queued rather
            // than as the app having ignored the request.
            await _concurrentInstalls.WaitAsync(cts.Token);
            holdsInstallSlot = true;

            var chosen = _uiExtensionHost?.ModInstallers.FirstOrDefault(i => i.CanInstall(sourcePath));

            Task<string> installTask;
            if (chosen != null)
            {
                var ctx = new SimpleInstallContext(config.ModsFolderPath, new LogServiceAdapter(_logService), _sessionState.ConsumePendingPreset());
                var installResult = await chosen.InstallAsync(sourcePath, ctx);
                if (installResult == null || !installResult.IsSuccess)
                {
                    // An installer that reports a reason failed; one that reports none was dismissed,
                    // and a wizard the user closed should not leave a red row behind.
                    if (!string.IsNullOrWhiteSpace(installResult?.ErrorMessage))
                    {
                        await FailAsync(targetMod, new InvalidOperationException(installResult!.ErrorMessage!), "Installer reported a failure");
                        return;
                    }

                    if (!isUpdate) modList.AllMods.Remove(targetMod);
                    targetMod.IsInstalling = false;
                    modList.RebuildDisplayedMods();
                    StatusMessage = "Install cancelled.";
                    return;
                }
                installTask = _modManagementService.InstallModFromMappingAsync(
                    sourcePath, baseName, targetBaseDir, installResult.FileMapping, isUpdate ? targetMod.ModRootPath : null, progress, cts.Token);
            }
            else
            {
                installTask = _modManagementService.InstallModAsync(sourcePath, targetBaseDir, isUpdate ? targetMod.ModRootPath : null, progress, cts.Token);
            }

            lock (_activeInstallTasks) _activeInstallTasks.Add(installTask);
            // Cancelling and failing both end with no installed path, and telling them apart is the
            // difference between dropping the row and keeping it: the user asked for one of them.
            Exception? failure = null;
            try { installedPath = await installTask; }
            catch (OperationCanceledException) { installedPath = string.Empty; }
            catch (Exception ex) { failure = ex; installedPath = string.Empty; }
            finally { lock (_activeInstallTasks) _activeInstallTasks.Remove(installTask); }

            if (failure != null)
            {
                await FailAsync(targetMod, failure, "Install task failed");
                return;
            }

            if (string.IsNullOrEmpty(installedPath))
            {
                if (!isUpdate)
                {
                    await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => {
                        modList.AllMods.Remove(targetMod);
                        modList.RebuildDisplayedMods();
                    });
                }
                targetMod.IsInstalling = false;
                StatusMessage = "Installation cancelled.";
                return;
            }

            targetMod.ModRootPath = installedPath;
            targetMod.IsArchive = false;
            
            _sessionState.NotifyModInstalled(targetMod, sourcePath);

            try
            {
                string sidecar = Path.Combine(installedPath, ".cmm_metadata.toml");
                if (_fileService.FileExists(sidecar))
                {
                    var meta = Nett.Toml.ReadFile<ModMetadata>(sidecar);
                    if (meta != null)
                    {
                        if (!string.IsNullOrEmpty(meta.Name) && string.Equals(targetMod.Name, baseName, StringComparison.OrdinalIgnoreCase))
                            targetMod.Name = meta.Name;
                        if (!string.IsNullOrEmpty(meta.Version) && meta.Version != "1.0.0")
                            targetMod.Version = meta.Version;
                        if (targetMod.Category == "Uncategorized" && !string.IsNullOrEmpty(meta.Category))
                            targetMod.Category = meta.Category;
                    }
                }
            }
            catch { }

            targetMod.IsInstalling = false;
            
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => {
                modList.UpdatePriorities();
                modList.UpdateCategories();
                modList.RebuildDisplayedMods();
            });
            
            _onModInstalled(targetMod, sourcePath);
            StatusMessage = $"Mod '{targetMod.Name}' installed.";
        }
        catch (Exception ex)
        {
            await FailAsync(targetMod, ex, "Installation error");
        }
        finally
        {
            if (holdsInstallSlot) _concurrentInstalls.Release();
            IsInstalling = modList.AllMods.Any(m => m.IsInstalling);
            cts.Dispose();
        }
    }

    /// <summary>
    /// Leaves the row in the list carrying the reason it failed, and the message in the status bar.
    /// A failed install has nothing on disk for a rescan to find, so removing the row is the same as
    /// never having shown it — which is what the user sees as a flicker.
    ///
    /// It applies to an update too: the target directory is replaced in place, so a failure partway
    /// can leave the previous install damaged, and holding the mod out of the mount is the safe
    /// reading until someone looks at it.
    /// </summary>
    private async Task FailAsync(Mod mod, Exception ex, string logContext)
    {
        _logService.LogError(logContext, ex);

        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            mod.IsInstalling  = false;
            mod.InstallProgress = 0;
            mod.InstallError  = ex.Message;
            _modListProvider().RebuildDisplayedMods();
        });

        StatusMessage = $"Install failed: {mod.Name} — {ex.Message}";
    }

    /// <summary>Clears the failure marks so the row goes back to being an ordinary mod.</summary>
    public void ClearInstallError(Mod mod) => mod.InstallError = null;

    public void CancelAll()
    {
        var installingMods = _modListProvider().AllMods.Where(m => m.IsInstalling).ToList();
        foreach (var mod in installingMods) mod.CancelInstall();
    }

    public async Task WaitForTasks()
    {
        if (_activeInstallTasks.Count > 0)
            await Task.WhenAll(_activeInstallTasks.ToArray());
    }

    private sealed class SimpleInstallContext : IInstallContext
    {
        public string TargetFolder { get; }
        public string DestinationFolder => TargetFolder;
        public IPluginLogger Log { get; }
        public FomodPreset? FomodPreset { get; }
        public SimpleInstallContext(string target, IPluginLogger log, FomodPreset? preset) 
        { TargetFolder = target; Log = log; FomodPreset = preset; }
    }

    private class LogServiceAdapter(ILogService log) : IPluginLogger
    {
        public void Log(string msg) => log.Log(msg);
        public void LogError(string msg, Exception? ex = null) => log.LogError(msg, ex);
    }
}
