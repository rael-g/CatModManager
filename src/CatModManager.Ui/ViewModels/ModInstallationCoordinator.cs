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
    private readonly IArchiveExtractor     _extractor;
    private readonly IFileService          _fileService;
    private readonly ILogService           _logService;
    private readonly AppSessionState       _sessionState;
    private readonly UiExtensionHost?      _uiExtensionHost;
    private readonly Func<GameConfigViewModel> _gameConfigProvider;
    private readonly Func<ModLibrary>   _libraryProvider;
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
            var installing = _libraryProvider().AllMods.Where(m => m.IsInstalling).ToList();
            if (installing.Count == 0) return 0;
            return installing.Average(m => m.InstallProgress);
        }
    }

    public bool IsTotalProgressIndeterminate => IsInstalling && TotalInstallProgress <= 0;

    public ModInstallationCoordinator(
        IModManagementService modManagementService,
        IModScanner modScanner,
        IArchiveExtractor extractor,
        IFileService fileService,
        ILogService logService,
        AppSessionState sessionState,
        UiExtensionHost? uiExtensionHost,
        Func<GameConfigViewModel> gameConfigProvider,
        Func<ModLibrary> libraryProvider,
        Action<Mod, string> onModInstalled)
    {
        _modManagementService = modManagementService;
        _modScanner = modScanner;
        _extractor = extractor;
        _fileService = fileService;
        _logService = logService;
        _sessionState = sessionState;
        _uiExtensionHost = uiExtensionHost;
        _gameConfigProvider = gameConfigProvider;
        _libraryProvider = libraryProvider;
        _onModInstalled = onModInstalled;
    }

    /// <summary>
    /// Asks the user which folder is the mod root and where it mounts. Null leaves the archive
    /// installed as it came, which is what every test that does not care about the dialog wants.
    /// </summary>
    public Func<InstallLayoutRequest, Task<InstallLayoutChoice?>>? AskInstallLayout { get; set; }

    /// <summary>Every file inside the source, relative to it and backslash-separated.</summary>
    private IReadOnlyList<string> Entries(string sourcePath)
    {
        if (!_fileService.DirectoryExists(sourcePath))
            return _extractor.GetFileList(sourcePath).ToList();

        return Directory.EnumerateFiles(sourcePath, "*", SearchOption.AllDirectories)
                        .Select(f => Path.GetRelativePath(sourcePath, f).Replace('/', '\\'))
                        .ToList();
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

        return string.IsNullOrWhiteSpace(name) ? "Mod" : name;
    }

    /// <summary>
    /// What to call this mod before the user says otherwise: a plugin's answer when it recognises the
    /// archive, and the file's own name when none does.
    /// </summary>
    private string SuggestedName(string sourcePath)
    {
        string? suggested = _sessionState.SuggestModName?.Invoke(sourcePath);
        return string.IsNullOrWhiteSpace(suggested) ? DeriveModName(sourcePath) : suggested;
    }

    /// <summary>
    /// The mod this install replaces, or null to make a new one.
    ///
    /// A plugin that recognised the archive decides, because it knows the file's identity and the
    /// name does not: one Nexus page spells its main file and its optional files the same, and
    /// matching on the name alone turns "install the optional patch" into "overwrite the mod".
    /// </summary>
    private static Mod? ExistingModFor(ModLibrary library, string baseName,
                                       (bool Answered, string? Folder) hint)
    {
        var (answered, folder) = hint;

        if (answered)
            return folder == null ? null : library.AllMods.FirstOrDefault(m =>
                string.Equals(m.ModRootPath, folder, StringComparison.OrdinalIgnoreCase));

        return library.AllMods.FirstOrDefault(m =>
            string.Equals(Path.GetFileName(m.ModRootPath), baseName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(m.Name, baseName, StringComparison.OrdinalIgnoreCase));
    }

    public Task InstallModAtMountPointAsync(string sourcePath, string? mountPointId) =>
        InstallAsync(sourcePath, mountPointId, order: null);

    public Task InstallAsync(PendingInstall order) =>
        InstallAsync(order.Request.Path, mountPointId: null, order);

    private async Task InstallAsync(string sourcePath, string? mountPointId, PendingInstall? order)
    {
        var config = _gameConfigProvider();

        if (string.IsNullOrEmpty(config.ModsFolderPath))
        {
            StatusMessage = "Error: Mods folder not set in Game Config.";
            return;
        }

        var chosenInstaller = _uiExtensionHost?.ModInstallers.FirstOrDefault(i => i.CanInstall(sourcePath));
        var request = order?.Request ?? _sessionState.DescribeDownload?.Invoke(sourcePath)
                      ?? new InstallRequest(sourcePath);
        string suggestedName = string.IsNullOrWhiteSpace(request.Name) ? SuggestedName(sourcePath) : request.Name;
        var hint = order == null
            ? _sessionState.ConsumeInstallFolderHint()
            : (order.FolderAnswered, order.Request.FolderToUpdate);

        var installer = chosenInstaller ?? new LayoutModInstaller(
            AskInstallLayout, Entries, config.EffectiveMountPoints, mountPointId, suggestedName);

        await InstallWithAsync(request, suggestedName, mountPointId, installer, hint);
    }

    /// <summary>
    /// Runs the installer, then installs each part it returns as its own row. The folder
    /// hint names one mod, so it only applies when the installer returns exactly one part.
    /// </summary>
    private async Task InstallWithAsync(
        InstallRequest request,
        string suggestedName,
        string? mountPointId,
        IModInstaller installer,
        (bool Answered, string? Folder) hint)
    {
        string sourcePath = request.Path;
        var ctx = new SimpleInstallContext(_gameConfigProvider().ModsFolderPath!,
            new LogServiceAdapter(_logService), request.FomodPreset);

        InstallResult? result;
        try { result = await installer.InstallAsync(sourcePath, ctx); }
        catch (Exception ex)
        {
            _logService.LogError($"Could not install '{Path.GetFileName(sourcePath)}'", ex);
            StatusMessage = $"Install failed: {Path.GetFileName(sourcePath)} — {ex.Message}";
            return;
        }

        if (result == null || !result.IsSuccess || result.Parts.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(result?.ErrorMessage))
            {
                _logService.LogError("Installer reported a failure", new InvalidOperationException(result!.ErrorMessage));
                StatusMessage = $"Install failed: {Path.GetFileName(sourcePath)} — {result.ErrorMessage}";
            }
            else
            {
                StatusMessage = "Install cancelled.";
            }
            return;
        }

        if (result.Parts.Count > 1) hint = default;

        foreach (var part in result.Parts)
            await InstallOneAsync(request, part.Name ?? suggestedName, part.FileMapping,
                                  part.MountPointId ?? mountPointId, hint);
    }

    /// <summary>
    /// Installs one mod: the row, the extraction, and the list afterwards. One call is one row, so an
    /// archive the user split into two roots comes through here twice.
    /// </summary>
    private async Task InstallOneAsync(
        InstallRequest request,
        string baseName,
        FileMapping mapping,
        string? mountPointId,
        (bool Answered, string? Folder) hint)
    {
        string sourcePath = request.Path;
        var config  = _gameConfigProvider();
        var library = _libraryProvider();
        string targetBaseDir = config.ModsFolderPath!;

        var mountPoint = config.EffectiveMountPoints.FirstOrDefault(mp => mp.Id == mountPointId)
                         ?? config.EffectiveMountPoints.FirstOrDefault();

        var existingMod = ExistingModFor(library, baseName, hint);

        Mod targetMod;
        bool isUpdate = existingMod != null;

        if (isUpdate)
        {
            targetMod = existingMod!;
            targetMod.IsInstalling = true;
            targetMod.InstallProgress = 0;
            targetMod.InstallError = null;
        }
        else
        {
            targetMod = new Mod(baseName, sourcePath, library.AllMods.Count + 1)
            {
                IsInstalling = true,
                InstallProgress = 0,
                // null means "use the default mount point" everywhere else (MountPointMatches,
                // the picker, the display name lookup). A literal "Default" is an id no game
                // defines — KOTOR uses "override", Skyrim/Starfield "data"/"root" — so it would
                // match no mount point at all and the mod would silently never mount.
                MountPointId = mountPoint?.Id,
                Group = "Uncategorized"
            };

            _sessionState.NotifyModInstalled(targetMod, sourcePath);

            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => {
                library.InsertNewMod(targetMod);
                library.NotifyChanged();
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

            await _concurrentInstalls.WaitAsync(cts.Token);
            holdsInstallSlot = true;

            var stages = _uiExtensionHost?.PostInstallStages ?? (IReadOnlyList<IPostInstallStage>)Array.Empty<IPostInstallStage>();

            if (stages.Count > 0)
            {
                var ctx = new SimpleInstallContext(targetBaseDir, new LogServiceAdapter(_logService), null);
                foreach (var stage in stages)
                    mapping = await stage.TransformAsync(sourcePath, mapping, ctx);
            }

            var installTask = _modManagementService.InstallModFromMappingAsync(
                sourcePath, baseName, targetBaseDir, mapping, isUpdate ? targetMod.ModRootPath : null, progress, cts.Token);

            lock (_activeInstallTasks) _activeInstallTasks.Add(installTask);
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
                        library.AllMods.Remove(targetMod);
                        library.NotifyChanged();
                    });
                }
                targetMod.IsInstalling = false;
                StatusMessage = "Installation cancelled.";
                return;
            }

            targetMod.ModRootPath = installedPath;

            _sessionState.NotifyModInstalled(targetMod, sourcePath);

            if (!string.IsNullOrEmpty(request.Version)) targetMod.Version = request.Version;
            if (!string.IsNullOrEmpty(request.Group)) targetMod.Group = request.Group;

            targetMod.IsInstalling = false;
            
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => {
                library.UpdatePriorities();
                library.NotifyChanged();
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
            IsInstalling = library.AllMods.Any(m => m.IsInstalling);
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
            _libraryProvider().NotifyChanged();
        });

        StatusMessage = $"Install failed: {mod.Name} — {ex.Message}";
    }

    /// <summary>Clears the failure marks so the row goes back to being an ordinary mod.</summary>
    public void ClearInstallError(Mod mod) => mod.InstallError = null;

    public void CancelAll()
    {
        var installingMods = _libraryProvider().AllMods.Where(m => m.IsInstalling).ToList();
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
