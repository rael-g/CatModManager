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

    /// <summary>Cancelled by <see cref="CancelAll"/>, so no install under way starts another part.</summary>
    private CancellationTokenSource _everything = new();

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
    /// The mod this install replaces, or null to make a new one.
    ///
    /// A request that says which folder it updates decides, because whoever made it knows the file
    /// and the name does not: a main file and its optional files are often spelled the same, and
    /// matching on the name alone turns "install the optional patch" into "overwrite the mod".
    /// </summary>
    private static Mod? ExistingModFor(ModLibrary library, string baseName,
                                       (bool Answered, string? Folder) hint)
    {
        var (answered, folder) = hint;
        var installed = library.AllMods.Where(m => !IsFailedFirstInstall(m) && !m.IsOverwrite);

        if (answered)
            return folder == null ? null : installed.FirstOrDefault(m =>
                string.Equals(m.ModRootPath, folder, StringComparison.OrdinalIgnoreCase));

        return installed.FirstOrDefault(m =>
            string.Equals(Path.GetFileName(m.ModRootPath), baseName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(m.Name, baseName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsFailedFirstInstall(Mod mod) => mod.AwaitsFirstInstall && mod.HasInstallError;

    public Task InstallModAtMountPointAsync(string sourcePath, string? mountPointId) =>
        InstallAsync(sourcePath, mountPointId, order: null);

    public Task InstallAsync(InstallRequest order) =>
        InstallAsync(order.Path, mountPointId: null, order);

    /// <summary>where each install records its install data. Unset, nothing is recorded.</summary>
    public InstallDataRecorder? InstallData { get; set; }

    private async Task InstallAsync(string sourcePath, string? mountPointId, InstallRequest? order)
    {
        var config = _gameConfigProvider();

        if (string.IsNullOrEmpty(config.ModsFolderPath))
        {
            StatusMessage = "Error: Mods folder not set in Game Config.";
            return;
        }

        var chosenInstaller = _uiExtensionHost?.ModInstallers.FirstOrDefault(i => i.CanInstall(sourcePath));
        var request = order ?? _sessionState.DescribeDownload?.Invoke(sourcePath)
                      ?? new InstallRequest(sourcePath);
        string suggestedName = string.IsNullOrWhiteSpace(request.Name) ? DeriveModName(sourcePath) : request.Name;
        (bool Answered, string? Folder) hint = order == null ? (false, null) : (true, order.FolderToUpdate);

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
        var cancelled = _everything.Token;
        var ctx = new SimpleInstallContext(_gameConfigProvider().ModsFolderPath!,
            new LogServiceAdapter(_logService),
            request.Choices is { } chosen && chosen.Installer == installer.Name ? chosen.Data : null);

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

        async Task InstallPartsAsync()
        {
            foreach (var part in result.Parts)
            {
                if (cancelled.IsCancellationRequested) return;

                var choices = part.Choices ?? result.Choices;
                await InstallOneAsync(request, part.Name ?? suggestedName, part.FileMapping,
                                      part.MountPointId ?? mountPointId, hint,
                                      choices == null ? null : new InstallerChoices(installer.Name, choices));
            }
        }

        await Tracked(InstallPartsAsync());
    }

    /// <summary>
    /// Makes <see cref="WaitForTasks"/> wait for all of <paramref name="install"/>: the list is only
    /// asked to be saved after the files are in place.
    /// </summary>
    private async Task Tracked(Task install)
    {
        lock (_activeInstallTasks) _activeInstallTasks.Add(install);
        try { await install; }
        finally { lock (_activeInstallTasks) _activeInstallTasks.Remove(install); }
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
        (bool Answered, string? Folder) hint,
        InstallerChoices? choices)
    {
        string sourcePath = request.Path;
        long? gameId = _sessionState.ReadOpenGameId?.Invoke();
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
                AwaitsFirstInstall = true,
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
                foreach (var failed in library.AllMods.Where(m => IsFailedFirstInstall(m) && m.Name == baseName).ToList())
                    library.AllMods.Remove(failed);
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

            var copied = new List<FileMove>();
            InstallPackage? package = null;

            async Task<string> IdentifyAndCopyAsync()
            {
                if (InstallData != null && !_fileService.DirectoryExists(sourcePath))
                    package = await InstallData.IdentifyAsync(sourcePath, cts.Token);

                return await _modManagementService.InstallModFromMappingAsync(sourcePath, baseName, targetBaseDir,
                    mapping, isUpdate ? targetMod.ModRootPath : null, progress, cts.Token, copied);
            }

            var installTask = IdentifyAndCopyAsync();

            Exception? failure = null;
            try { installedPath = await installTask; }
            catch (OperationCanceledException) { installedPath = string.Empty; }
            catch (Exception ex) { failure = ex; installedPath = string.Empty; }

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

            if (isUpdate) await DeleteLeftoversAsync(targetMod, installedPath, targetBaseDir, gameId, copied);

            targetMod.ModRootPath = installedPath;
            targetMod.AwaitsFirstInstall = false;

            _sessionState.NotifyModInstalled(targetMod, sourcePath);

            if (!string.IsNullOrEmpty(request.Version)) targetMod.Version = request.Version;
            if (!string.IsNullOrEmpty(request.Group)) targetMod.Group = request.Group;

            targetMod.IsInstalling = false;

            if (InstallData != null && gameId is { } game)
                await RecordAsync(game, targetMod, new InstallData
                {
                    Package = package,
                    Origin = request.Origin ?? _sessionState.DescribeDownload?.Invoke(sourcePath)?.Origin,
                    Result = copied,
                    Choices = choices,
                });
            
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

    /// <summary>The new version is in place by now, so failing to clean up does not undo the update.</summary>
    private async Task DeleteLeftoversAsync(
        Mod mod, string folder, string modsFolder, long? gameId, IReadOnlyList<FileMove> copied)
    {
        if (!IsInside(folder, modsFolder)) return;

        try
        {
            var previous = InstallData != null && gameId is { } game
                ? await InstallData.LoadAsync(game, folder)
                : [];
            await Task.Run(() => UpdateLeftovers.Delete(
                mod.Name, folder, previous, copied.Select(move => move.Destination).ToList(), _logService));
        }
        catch (Exception ex) { _logService.LogError($"Could not delete what '{mod.Name}' no longer brings", ex); }
    }

    private static bool IsInside(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar,
            StringComparison.Ordinal);

    /// <summary>The mod is installed by now, so failing to record how does not undo it.</summary>
    private async Task RecordAsync(long gameId, Mod mod, InstallData data)
    {
        try { await InstallData!.RecordAsync(gameId, mod, data); }
        catch (Exception ex) { _logService.LogError($"Could not record how '{mod.Name}' was installed", ex); }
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
        var everything = _everything;
        _everything = new();
        everything.Cancel();

        var installingMods = _libraryProvider().AllMods.Where(m => m.IsInstalling).ToList();
        foreach (var mod in installingMods) mod.CancelInstall();
    }

    public async Task WaitForTasks()
    {
        Task[] installs;
        lock (_activeInstallTasks) installs = [.. _activeInstallTasks];
        await Task.WhenAll(installs);
    }

    private sealed class SimpleInstallContext : IInstallContext
    {
        public string TargetFolder { get; }
        public string DestinationFolder => TargetFolder;
        public IPluginLogger Log { get; }
        public string? Choices { get; }
        public SimpleInstallContext(string target, IPluginLogger log, string? choices) 
        { TargetFolder = target; Log = log; Choices = choices; }
    }

    private class LogServiceAdapter(ILogService log) : IPluginLogger
    {
        public void Log(string msg) => log.Log(msg);
        public void LogError(string msg, Exception? ex = null) => log.LogError(msg, ex);
    }
}
