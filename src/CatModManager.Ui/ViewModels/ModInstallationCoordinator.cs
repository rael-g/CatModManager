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
        IArchiveExtractor extractor,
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
        _extractor = extractor;
        _fileService = fileService;
        _logService = logService;
        _sessionState = sessionState;
        _uiExtensionHost = uiExtensionHost;
        _gameConfigProvider = gameConfigProvider;
        _modListProvider = modListProvider;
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

        // Nothing sensible left — a filesystem root, say. Better a placeholder than a blank row.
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
    private static Mod? ExistingModFor(ModListViewModel modList, string baseName,
                                       (bool Answered, string? Folder) hint)
    {
        var (answered, folder) = hint;

        if (answered)
            return folder == null ? null : modList.AllMods.FirstOrDefault(m =>
                string.Equals(m.ModRootPath, folder, StringComparison.OrdinalIgnoreCase));

        return modList.AllMods.FirstOrDefault(m =>
            string.Equals(Path.GetFileName(m.ModRootPath), baseName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(m.Name, baseName, StringComparison.OrdinalIgnoreCase));
    }

    public async Task InstallModAtMountPointAsync(string sourcePath, string? mountPointId)
    {
        var config = _gameConfigProvider();

        if (string.IsNullOrEmpty(config.ModsFolderPath))
        {
            StatusMessage = "Error: Mods folder not set in Game Config.";
            return;
        }

        var chosenInstaller = _uiExtensionHost?.ModInstallers.FirstOrDefault(i => i.CanInstall(sourcePath));
        string suggestedName = SuggestedName(sourcePath);
        var hint = _sessionState.ConsumeInstallFolderHint();

        // A FOMOD wizard already asks both questions, so asking again is the user answering twice.
        if (chosenInstaller != null || AskInstallLayout == null)
        {
            await InstallOneAsync(sourcePath, suggestedName, null, mountPointId, chosenInstaller, hint);
            return;
        }

        // Asked before any row exists, so cancelling leaves the list exactly as it was.
        IReadOnlyList<string> entries;
        try { entries = Entries(sourcePath); }
        catch (Exception ex)
        {
            _logService.LogError($"Could not read '{Path.GetFileName(sourcePath)}'", ex);
            StatusMessage = $"Could not read '{Path.GetFileName(sourcePath)}' — {ex.Message}";
            return;
        }

        // Nothing inside is a message, the same as nothing readable. A zip of zero bytes and a valid
        // empty one both list cleanly as zero files, and carrying on offers "the archive as it came
        // — 0 files", makes the row, and leaves an empty folder that looks installed. The browser's
        // 0-byte placeholder beside a running .part download is exactly this file.
        if (entries.Count == 0)
        {
            StatusMessage = $"'{Path.GetFileName(sourcePath)}' has nothing in it — nothing to install.";
            _logService.Log(StatusMessage);
            return;
        }

        var answer  = await AskInstallLayout(new InstallLayoutRequest(
            sourcePath, ArchiveNode.Build(entries), config.EffectiveMountPoints, mountPointId, suggestedName));

        if (answer == null || answer.Roots.Count == 0) { StatusMessage = "Install cancelled."; return; }

        if (answer.Merge && answer.Roots.Count > 1)
        {
            var merged = new FileMapping();
            foreach (var root in answer.Roots)
                merged.AddRange(ArchiveNode.MappingForRoot(root.Path, entries));

            await InstallOneAsync(sourcePath, answer.Primary.Name, merged,
                                  answer.Primary.MountPointId, null, hint);
            return;
        }

        // Only the first root can be the mod the plugin pointed at; the others are new by definition.
        foreach (var root in answer.Roots)
        {
            await InstallOneAsync(sourcePath, root.Name,
                                  ArchiveNode.MappingForRoot(root.Path, entries), root.MountPointId, null, hint);
            hint = default;
        }
    }

    /// <summary>
    /// Installs one mod: the row, the extraction, and the list afterwards. One call is one row, so an
    /// archive the user split into two roots comes through here twice.
    /// </summary>
    private async Task InstallOneAsync(
        string sourcePath,
        string baseName,
        FileMapping? layoutMapping,
        string? mountPointId,
        IModInstaller? chosenInstaller,
        (bool Answered, string? Folder) hint)
    {
        var config  = _gameConfigProvider();
        var modList = _modListProvider();
        string targetBaseDir = config.ModsFolderPath!;

        var mountPoint = config.EffectiveMountPoints.FirstOrDefault(mp => mp.Id == mountPointId)
                         ?? config.EffectiveMountPoints.FirstOrDefault();

        var existingMod = ExistingModFor(modList, baseName, hint);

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
                // the picker, the display name lookup). A literal "Default" is an id no game
                // defines — KOTOR uses "override", Skyrim/Starfield "data"/"root" — so it would
                // match no mount point at all and the mod would silently never mount.
                MountPointId = mountPoint?.Id,
                Category = "Uncategorized"
            };

            _sessionState.NotifyModInstalled(targetMod, sourcePath);

            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => {
                modList.InsertNewMod(targetMod);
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
            // run to hundreds of megabytes per archive. Unbounded, three downloads finishing at
            // once start three extractions at once on top of whatever is already running. The row is
            // already in the list by now, so waiting here reads as queued rather than as ignored.
            await _concurrentInstalls.WaitAsync(cts.Token);
            holdsInstallSlot = true;

            var stages = _uiExtensionHost?.PostInstallStages ?? (IReadOnlyList<IPostInstallStage>)Array.Empty<IPostInstallStage>();

            Task<string> installTask;
            if (chosenInstaller != null || stages.Count > 0 || layoutMapping != null)
            {
                var ctx = new SimpleInstallContext(targetBaseDir, new LogServiceAdapter(_logService),
                    chosenInstaller != null ? _sessionState.ConsumePendingPreset() : null);

                FileMapping mapping;
                if (chosenInstaller != null)
                {
                    var installResult = await chosenInstaller.InstallAsync(sourcePath, ctx);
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
                    mapping = installResult.FileMapping;
                }
                else
                {
                    mapping = layoutMapping ?? ArchiveNode.MappingForRoot("", Entries(sourcePath));
                }

                foreach (var stage in stages)
                    mapping = await stage.TransformAsync(sourcePath, mapping, ctx);

                installTask = _modManagementService.InstallModFromMappingAsync(
                    sourcePath, baseName, targetBaseDir, mapping, isUpdate ? targetMod.ModRootPath : null, progress, cts.Token);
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
