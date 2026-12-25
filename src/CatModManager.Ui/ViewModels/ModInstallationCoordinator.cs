using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.Core.Imports;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;

namespace CatModManager.Ui.ViewModels;

/// <summary>What is asked about a package that only has the name of a mod in the list.</summary>
public sealed record SameNameQuestion(string ModName, string Version, string Package);

/// <summary>The first member is what closing the question is worth.</summary>
public enum SameNameAnswer { Cancel, Update, Join, Beside }

/// <param name="Joined">The packages that were joined to the mod, which its update drops.</param>
public sealed record JoinedUpdateQuestion(string ModName, IReadOnlyList<string> Joined);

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

    /// <summary>Unset, an install updates the mod of its name unless its request says not to.</summary>
    public Func<SameNameQuestion, Task<SameNameAnswer>>? AskSameName { get; set; }

    /// <summary>Unset, a joined mod is updated like any other.</summary>
    public Func<JoinedUpdateQuestion, Task<bool>>? ConfirmJoinedUpdate { get; set; }

    /// <summary>Held while an install finds its mod or adds its row, never while a question is open.</summary>
    private readonly SemaphoreSlim _matching = new(1, 1);

    /// <summary>Held while questions are open, so that they come one at a time.</summary>
    private readonly SemaphoreSlim _asking = new(1, 1);

    private readonly Dictionary<Mod, TaskCompletionSource> _underWay = new();

    private enum InstallWay { New, Update, Join }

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
    /// The mod of the folder the request names, or else of the same name, not counting those the
    /// same package has just made.
    ///
    /// A request that says which folder it updates decides, because whoever made it knows the file
    /// and the name does not: a main file and its optional files are often spelled the same, and
    /// matching on the name alone turns "install the optional patch" into "overwrite the mod".
    /// </summary>
    private static Mod? ExistingModFor(ModLibrary library, string baseName, string? folder,
                                       IReadOnlySet<Mod> samePackage)
    {
        var installed = library.AllMods.Where(m => !IsFailedFirstInstall(m) && !m.IsOverwrite);

        if (folder != null)
            return installed.FirstOrDefault(m =>
                string.Equals(m.ModRootPath, folder, StringComparison.OrdinalIgnoreCase));

        return installed.Except(samePackage).FirstOrDefault(m =>
            string.Equals(Path.GetFileName(m.ModRootPath), baseName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(m.Name, baseName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsFailedFirstInstall(Mod mod) => mod.AwaitsFirstInstall && mod.HasInstallError;

    public Task InstallModAtMountPointAsync(string sourcePath, string? mountPointId) =>
        InstallAsync(sourcePath, mountPointId, order: null);

    public Task InstallAsync(InstallRequest order) =>
        InstallAsync(order.Path, mountPointId: null, order);

    /// <summary>
    /// Offered every file before it is installed as a mod. True when it was taken as something else.
    /// Wired by the host.
    /// </summary>
    public Func<string, Task<bool>>? OfferImport { get; set; }

    /// <summary>Installs a file the user would rather have as a mod, without offering it again.</summary>
    public Task InstallAsModAsync(InstallRequest order) =>
        InstallAsync(order.Path, mountPointId: null, order, offered: true);

    /// <summary>Has an installer say what to copy from a package of an import, and installs nothing.</summary>
    /// <returns>Null when the user has to be asked and may not be, or gave up.</returns>
    public async Task<PlannedInstall?> PlanAsync(
        PlanRequest request, IReadOnlyList<MountPointDef> mountPoints, string destination)
    {
        var installer = _uiExtensionHost?.ModInstallers.FirstOrDefault(i => i.CanInstall(request.Package))
                        ?? new LayoutModInstaller(
                            AskInstallLayout, Entries, mountPoints, request.MountPointId, request.ModName);
        if (!request.MayAsk && !installer.HeedsMayAsk) return null;

        var choices = request.Choices is { } chosen && chosen.Installer == installer.Name ? chosen.Data : null;
        var log = new LogServiceAdapter(_logService);
        var result = await installer.InstallAsync(request.Package,
            new SimpleInstallContext(destination, log, choices) { MayAsk = request.MayAsk });

        if (!result.IsSuccess || result.Parts.Count == 0)
            return string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? null
                : throw new InvalidOperationException(result.ErrorMessage);

        var fallback = mountPoints.FirstOrDefault()?.Id;
        bool SameMountPoint(InstalledPart p) => string.Equals(
            p.MountPointId ?? fallback, request.MountPointId ?? fallback, StringComparison.OrdinalIgnoreCase);
        bool SameName(InstalledPart p) =>
            string.Equals(p.Name ?? request.ModName, request.ModName, StringComparison.OrdinalIgnoreCase);

        var taken = result.Parts.OrderByDescending(SameMountPoint).ThenByDescending(SameName).First();
        var mapping = taken.FileMapping;
        var stages = new SimpleInstallContext(destination, log, null);
        foreach (var stage in _uiExtensionHost?.PostInstallStages ?? (IReadOnlyList<IPostInstallStage>)[])
            mapping = await stage.TransformAsync(request.Package, mapping, stages);

        var left = result.Parts.Where(p => p != taken).Select(p => p.Name ?? request.ModName).ToList();
        var note = left.Count == 0 ? null : $"Left out of the mod: {string.Join(", ", left)}.";
        if (note != null) _logService.Log($"'{request.ModName}' of an import. {note}");

        var data = taken.Choices ?? result.Choices;
        return new PlannedInstall(mapping.ToList(), data == null ? null : new InstallerChoices(installer.Name, data))
        {
            Note = note,
        };
    }

    /// <summary>The links deployed now, so that what an update deletes is not taken for the game's doing.</summary>
    public DeployedFiles? Deployed { get; set; }

    /// <summary>Where each install records its install data. Unset, nothing is recorded.</summary>
    public InstallDataRecorder? InstallData { get; set; }

    private async Task InstallAsync(
        string sourcePath, string? mountPointId, InstallRequest? order, bool offered = false)
    {
        if (!offered && OfferImport != null && await OfferImport(sourcePath)) return;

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
            var made = new HashSet<Mod>();
            foreach (var part in result.Parts)
            {
                if (cancelled.IsCancellationRequested) return;

                var choices = part.Choices ?? result.Choices;
                await InstallOneAsync(request, part.Name ?? suggestedName, part.FileMapping,
                                      part.MountPointId ?? mountPointId, hint, made, cancelled,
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
    /// Settles which row an install is and marks it as installing. Waits for an install already
    /// under way, or being asked about, on the mod it would land on.
    /// </summary>
    /// <returns>
    /// Null when the user gave up, or everything was cancelled. <c>Error</c> is what the row carried.
    /// </returns>
    private async Task<(Mod Mod, InstallWay Way, string? Error)?> ClaimAsync(
        InstallRequest request,
        string baseName,
        Func<Mod> newRow,
        (bool Answered, string? Folder) hint,
        IReadOnlySet<Mod> samePackage,
        long? gameId,
        CancellationToken cancelled)
    {
        var library = _libraryProvider();
        while (true)
        {
            Task? busy = null;
            Mod? match;
            TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);

            await _matching.WaitAsync();
            try
            {
                if (cancelled.IsCancellationRequested) return null;

                match = ExistingModFor(library, baseName, hint.Folder, samePackage);
                if (match == null) return (await AddRowAsync(newRow(), request, hold), InstallWay.New, null);

                if (_underWay.TryGetValue(match, out var running)) busy = running.Task;
                else _underWay[match] = hold;
            }
            finally { _matching.Release(); }

            if (busy != null)
            {
                await busy;
                continue;
            }

            InstallWay? way = null;
            try { way = await WayAsync(match, request, hint, gameId); }
            finally
            {
                if (way is null or InstallWay.New || cancelled.IsCancellationRequested)
                {
                    _underWay.Remove(match);
                    hold.SetResult();
                }
            }

            if (way is not { } chosen || cancelled.IsCancellationRequested) return null;

            if (chosen == InstallWay.New)
                return (await AddRowAsync(newRow(), request,
                    new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)), chosen, null);

            var error = match.InstallError;
            match.IsInstalling = true;
            match.InstallProgress = 0;
            match.InstallError = null;
            return (match, chosen, error);
        }
    }

    /// <summary>Puts the row of a new mod on the list, in place of one of its name that failed.</summary>
    private async Task<Mod> AddRowAsync(Mod mod, InstallRequest request, TaskCompletionSource done)
    {
        var library = _libraryProvider();
        _underWay[mod] = done;
        _sessionState.NotifyModInstalled(mod, request.Path);
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            foreach (var failed in library.AllMods
                         .Where(m => IsFailedFirstInstall(m) && m.Name == mod.Name).ToList())
                library.AllMods.Remove(failed);
            library.InsertNewMod(mod);
            library.NotifyChanged();
        });
        return mod;
    }

    /// <summary>What an install does to the mod it matches. Null when the user gave up.</summary>
    private async Task<InstallWay?> WayAsync(
        Mod mod, InstallRequest request, (bool Answered, string? Folder) hint, long? gameId)
    {
        var joined = await JoinedToAsync(mod, gameId);
        var asksName = hint.Folder == null && AskSameName != null;
        if (!asksName && (joined.Count == 0 || ConfirmJoinedUpdate == null))
            return hint.Folder == null && hint.Answered ? InstallWay.New : InstallWay.Update;

        await _asking.WaitAsync();
        try { return await AskWayAsync(mod, request, hint, joined); }
        finally { _asking.Release(); }
    }

    /// <summary>The packages joined to the mod, which updating it drops.</summary>
    private async Task<IReadOnlyList<string>> JoinedToAsync(Mod mod, long? gameId)
    {
        if (InstallData == null || gameId is not { } game) return [];

        var packages = await InstallData.LoadAsync(game, mod.ModRootPath);
        return packages.Skip(1).Select(data => data.Package?.FileName ?? "a folder").ToList();
    }

    private async Task<InstallWay?> AskWayAsync(
        Mod mod, InstallRequest request, (bool Answered, string? Folder) hint, IReadOnlyList<string> joined)
    {
        if (hint.Folder == null)
        {
            if (AskSameName == null)
            {
                if (hint.Answered) return InstallWay.New;
            }
            else
            {
                var package = Path.GetFileName(Path.TrimEndingDirectorySeparator(request.Path));
                switch (await AskSameName(new SameNameQuestion(mod.Name, mod.Version, package)))
                {
                    case SameNameAnswer.Join: return InstallWay.Join;
                    case SameNameAnswer.Beside: return InstallWay.New;
                    case SameNameAnswer.Cancel: return null;
                }
            }
        }

        if (ConfirmJoinedUpdate == null || joined.Count == 0) return InstallWay.Update;

        return await ConfirmJoinedUpdate(new JoinedUpdateQuestion(mod.Name, joined)) ? InstallWay.Update : null;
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
        ISet<Mod> made,
        CancellationToken cancelled,
        InstallerChoices? choices)
    {
        string sourcePath = request.Path;
        long? gameId = _sessionState.ReadOpenGameId?.Invoke();
        var config  = _gameConfigProvider();
        var library = _libraryProvider();
        string targetBaseDir = config.ModsFolderPath!;

        var mountPoint = config.EffectiveMountPoints.FirstOrDefault(mp => mp.Id == mountPointId)
                         ?? config.EffectiveMountPoints.FirstOrDefault();

        Mod NewRow() => new(baseName, sourcePath, library.AllMods.Count + 1)
        {
            IsInstalling = true,
            AwaitsFirstInstall = true,
            InstallProgress = 0,
            // null means "use the default mount point" everywhere else (MountPointMatches,
            // the picker, the display name lookup). A literal "Default" is an id no game
            // defines (KOTOR uses "override", Skyrim/Starfield "data"/"root"), so it would
            // match no mount point at all and the mod would silently never mount.
            MountPointId = mountPoint?.Id,
            GameMountPointId = mountPoint?.Id,
            Group = "Uncategorized"
        };

        var claim = await ClaimAsync(request, baseName, NewRow, hint, (IReadOnlySet<Mod>)made, gameId, cancelled);
        if (claim is not var (targetMod, way, errorBefore))
        {
            StatusMessage = "Install cancelled.";
            return;
        }

        bool isUpdate = way != InstallWay.New;
        if (!isUpdate) made.Add(targetMod);

        var cts = new CancellationTokenSource();
        targetMod.SetInstallCancellationTokenSource(cts);

        StatusMessage = $"Installing {targetMod.Name}...";
        IsInstalling = true;

        // Released in the outer finally rather than next to the extraction: there are early returns
        // between acquiring it and finishing, and each one would otherwise leak a slot until the
        // limit was exhausted and installs stopped starting at all.
        bool holdsInstallSlot = false;

        OverMod? over = null;
        bool ModIsAsItWas() => isUpdate && over?.Written != true;

        async Task CancelledAsync()
        {
            if (!isUpdate)
            {
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => {
                    library.AllMods.Remove(targetMod);
                    library.NotifyChanged();
                });
            }
            targetMod.IsInstalling = false;
            if (ModIsAsItWas()) targetMod.InstallError = errorBefore;
            StatusMessage = "Installation cancelled.";
        }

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

            IReadOnlyList<InstallData> previous = [];

            async Task<string> IdentifyAndCopyAsync()
            {
                if (isUpdate && InstallData != null && gameId is { } open)
                    previous = await InstallData.LoadAsync(open, targetMod.ModRootPath);

                if (InstallData != null && !_fileService.DirectoryExists(sourcePath))
                    package = await InstallData.IdentifyAsync(sourcePath, cts.Token);

                over = isUpdate
                    ? new OverMod(targetMod.Name, previous, way == InstallWay.Update,
                                  Path.GetFileName(Path.TrimEndingDirectorySeparator(sourcePath)))
                    : null;
                return await _modManagementService.InstallModFromMappingAsync(sourcePath, baseName, targetBaseDir,
                    mapping, isUpdate ? targetMod.ModRootPath : null, progress, cts.Token, copied, over);
            }

            var installTask = IdentifyAndCopyAsync();

            Exception? failure = null;
            try { installedPath = await installTask; }
            catch (OperationCanceledException) { installedPath = string.Empty; }
            catch (Exception ex) { failure = ex; installedPath = string.Empty; }

            if (failure != null)
            {
                await FailAsync(targetMod, failure, "Install task failed", ModIsAsItWas() ? errorBefore : failure.Message);
                return;
            }

            if (string.IsNullOrEmpty(installedPath))
            {
                await CancelledAsync();
                return;
            }

            if (way == InstallWay.Update)
                await DeleteLeftoversAsync(targetMod, installedPath, targetBaseDir, previous, copied);

            targetMod.ModRootPath = installedPath;
            targetMod.AwaitsFirstInstall = false;

            _sessionState.NotifyModInstalled(targetMod, sourcePath);

            if (way != InstallWay.Join)
            {
                if (!string.IsNullOrEmpty(request.Version)) targetMod.Version = request.Version;
                if (!string.IsNullOrEmpty(request.Group)) targetMod.Group = request.Group;
            }

            targetMod.IsInstalling = false;

            if (InstallData != null && gameId is { } game)
                await RecordAsync(game, targetMod, new InstallData
                {
                    Package = package,
                    Origin = request.Origin ?? _sessionState.DescribeDownload?.Invoke(sourcePath)?.Origin,
                    Result = copied,
                    Choices = choices,
                }, join: way == InstallWay.Join);
            
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => {
                library.UpdatePriorities();
                library.NotifyChanged();
            });
            
            _onModInstalled(targetMod, sourcePath);
            StatusMessage = $"Mod '{targetMod.Name}' installed.";
        }
        catch (OperationCanceledException) when (!holdsInstallSlot) { await CancelledAsync(); }
        catch (Exception ex)
        {
            await FailAsync(targetMod, ex, "Installation error", ModIsAsItWas() ? errorBefore : ex.Message);
        }
        finally
        {
            if (holdsInstallSlot) _concurrentInstalls.Release();
            IsInstalling = library.AllMods.Any(m => m.IsInstalling);
            cts.Dispose();
            if (_underWay.Remove(targetMod, out var done)) done.SetResult();
        }
    }

    /// <summary>The new version is in place by now, so failing to clean up does not undo the update.</summary>
    private async Task DeleteLeftoversAsync(
        Mod mod, string folder, string modsFolder, IReadOnlyList<InstallData> previous,
        IReadOnlyList<FileMove> copied)
    {
        if (!IsInside(folder, modsFolder)) return;

        try
        {
            await Task.Run(() =>
            {
                using var writes = Deployed?.Begin();
                UpdateLeftovers.Delete(
                    mod.Name, folder, previous, copied.Select(move => move.Destination).ToList(), _logService,
                    writes);
            });
        }
        catch (Exception ex) { _logService.LogError($"Could not delete what '{mod.Name}' no longer brings", ex); }
    }

    private static bool IsInside(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar,
            StringComparison.Ordinal);

    /// <summary>The mod is installed by now, so failing to record how does not undo it.</summary>
    private async Task RecordAsync(long gameId, Mod mod, InstallData data, bool join)
    {
        try { await InstallData!.RecordAsync(gameId, mod, data, join); }
        catch (Exception ex) { _logService.LogError($"Could not record how '{mod.Name}' was installed", ex); }
    }

    /// <summary>
    /// Leaves the row in the list carrying <paramref name="rowError"/>, and the reason in the status bar.
    /// A failed install has nothing on disk for a rescan to find, so removing the row is the same as
    /// never having shown it — which is what the user sees as a flicker.
    ///
    /// An update or a join that failed after writing carries the reason too: the folder is written in
    /// place, so the previous install may be damaged, and holding the mod out of the mount is the safe
    /// reading until someone looks at it. One that wrote nothing keeps what it had.
    /// </summary>
    private async Task FailAsync(Mod mod, Exception ex, string logContext, string? rowError)
    {
        _logService.LogError(logContext, ex);

        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            mod.IsInstalling  = false;
            mod.InstallProgress = 0;
            mod.InstallError  = rowError;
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
        public bool MayAsk { get; init; } = true;
        public SimpleInstallContext(string target, IPluginLogger log, string? choices) 
        { TargetFolder = target; Log = log; Choices = choices; }
    }

    private class LogServiceAdapter(ILogService log) : IPluginLogger
    {
        public void Log(string msg) => log.Log(msg);
        public void LogError(string msg, Exception? ex = null) => log.LogError(msg, ex);
    }
}
