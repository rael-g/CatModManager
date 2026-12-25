using CatModManager.PluginSdk;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Core.Services;

public class ProcessService : IProcessService
{
    private readonly ILogService _logService;
    private readonly IProcessRunner _runner;
    private readonly TimeSpan _gameWatchWindow;
    private readonly TimeSpan _handoverWindow;
    private readonly IClock   _clock;

    /// <summary>How often the game is looked for while the watch window is open.</summary>
    private static readonly TimeSpan GamePollInterval = TimeSpan.FromMilliseconds(100);

    /// <param name="gameWatchWindow">
    /// How long to keep looking for the game after the launcher is started. Overridable so tests
    /// that exercise the window expiring do not have to spend the real minute doing it.
    /// </param>
    /// <param name="handoverWindow">
    /// How long to keep looking after the processes being waited on have all exited. A launcher runs
    /// from the game's own folder and quits as soon as the game takes over, so treating the first
    /// exit as the end of the session unmounted the game while it was still loading.
    ///
    /// Never longer than <paramref name="gameWatchWindow"/>: waiting longer for a successor than for
    /// the game itself makes no sense, and it is what let a test with a short window inherit the
    /// twenty-second default.
    /// </param>
    public ProcessService(ILogService logService, IProcessRunner? runner = null, TimeSpan? gameWatchWindow = null,
                          TimeSpan? handoverWindow = null, IClock? clock = null)
    {
        _logService = logService;
        _runner = runner ?? new DefaultProcessRunner();
        _clock  = clock  ?? new SystemClock();
        _gameWatchWindow = gameWatchWindow ?? TimeSpan.FromSeconds(60);
        _handoverWindow  = handoverWindow  ?? Shorter(TimeSpan.FromSeconds(20), _gameWatchWindow);
    }

    private static TimeSpan Shorter(TimeSpan a, TimeSpan b) => a < b ? a : b;

    public async Task<ProcessRunResult> StartProcessAsync(string filePath, string arguments, bool runAsAdmin, bool waitForChildren = true, string? watchFolder = null, CancellationToken ct = default, IProgress<LaunchPhase>? phase = null)
    {
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = filePath,
                Arguments = arguments,

                // Only when elevating, which needs the shell verb and is Windows-only. Otherwise
                // false, so that a command which does not exist fails here with an exception we can
                // report. With it true on Linux, .NET hands the name to the desktop's default
                // handler instead: launching "wine" without wine installed produced a process, a
                // success, and no log line at all.
                UseShellExecute = runAsAdmin,
                Verb = runAsAdmin ? "runas" : ""
            };

            var started = await Task.Run(() => _runner.Start(info));
            if (started == null) return new ProcessRunResult(false, false);

            if (!waitForChildren) return new ProcessRunResult(true, false, WatchHandedOver(started, filePath));

            bool observed = await WaitForGameDirectoryProcesses(watchFolder ?? DirectoryOf(filePath), ct, phase);

            return new ProcessRunResult(true, observed);
        }
        catch (OperationCanceledException)
        {
            // Giving up on the search is not a failure to start: the game was launched, and whoever
            // cancelled is the one who decides what that means.
            throw;
        }
        catch (Exception ex)
        {
            _logService.LogError($"Failed to start process: {filePath}", ex);
            return new ProcessRunResult(false, false);
        }
    }

    /// <summary>
    /// Waits on a process that was handed over to the user, and writes the exit code to the log when
    /// it is not zero.
    ///
    /// Starting a program is not running it: a tool that dies on its own a moment later — a missing
    /// library, an argument it will not take, a Wine prefix it cannot reach — started successfully
    /// and is not on screen, and the exit code is the only thing that ever said so.
    /// </summary>
    private async Task WatchHandedOver(Process process, string filePath)
    {
        await _runner.WaitForExitAsync(process);

        if (_runner.GetExitCode(process) is int code && code != 0)
            _logService.LogError($"'{filePath}' exited with code {code}.");
    }

    /// <summary>
    /// The folder holding <paramref name="fileName"/>, or null when it is a bare command name
    /// resolved through PATH — "steam" is not a file in the working directory, and treating it as
    /// one made this watch the working directory and find nothing for the whole window.
    /// </summary>
    private static string? DirectoryOf(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        if (fileName.IndexOf(Path.DirectorySeparatorChar) < 0 &&
            fileName.IndexOf(Path.AltDirectorySeparatorChar) < 0)
            return null;

        try { return Path.GetDirectoryName(Path.GetFullPath(fileName)); }
        catch { return null; }
    }

    /// <summary>
    /// Waits for the game to exit. Returns whether it was ever seen at all — a launch that never
    /// produced a process in the game folder is not a session that ended, and callers that undo
    /// things on exit must not treat it as one.
    ///
    /// A cohort exiting does not end the session. A launcher runs from the game's own folder and
    /// quits the moment it has handed over, so the game that follows has to be given time to appear.
    /// </summary>
    private async Task<bool> WaitForGameDirectoryProcesses(string? gameDir, CancellationToken ct, IProgress<LaunchPhase>? phase)
    {
        if (string.IsNullOrEmpty(gameDir)) return false;

        phase?.Report(LaunchPhase.LookingForTheGame);

        var prefix = Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var userSession = _runner.GetSessionId(Process.GetCurrentProcess());

        bool everSeen = false;
        var  deadline = _clock.UtcNow + _gameWatchWindow;

        while (_clock.UtcNow < deadline)
        {
            await _clock.Delay(GamePollInterval, ct);

            var children = ProcessesUnder(prefix, userSession);
            if (children.Count == 0) continue;

            if (!everSeen)
            {
                everSeen = true;
                phase?.Report(LaunchPhase.Playing);
            }

            _logService.Log($"Detected {children.Count} game process(es); waiting for exit...");
            await Task.WhenAll(children.Select(p => _runner.WaitForExitAsync(p)));

            deadline = _clock.UtcNow + _handoverWindow;
        }

        if (!everSeen) ReportNothingMatched(gameDir, prefix, userSession);

        return everSeen;
    }

    private List<Process> ProcessesUnder(string prefix, int? userSession)
    {
        var found = new List<Process>();
        foreach (var proc in _runner.GetProcesses())
        {
            try
            {
                if (userSession is int mine && _runner.GetSessionId(proc) is int theirs && theirs != mine)
                    continue;
                if (RunsFrom(prefix, _runner.GetMainModuleFileName(proc), _runner.GetLaunchPath(proc),
                             _runner.GetWinePrefix(proc)))
                    found.Add(proc);
            }
            catch { }
        }
        return found;
    }

    /// <summary>
    /// Says what was being looked for and what was running instead.
    ///
    /// "No game process appeared" is true and useless: every reason it can be wrong — the folder
    /// configured is not the folder the game runs from, a launch path in a form nothing translates,
    /// a library on another mount — looks the same from outside, and the paths tell them apart.
    /// </summary>
    private void ReportNothingMatched(string gameDir, string prefix, int? userSession)
    {
        _logService.Log($"No game process appeared under '{gameDir}' within the wait window.");

        var candidates = new List<string>();
        foreach (var proc in _runner.GetProcesses())
        {
            try
            {
                if (userSession is int mine && _runner.GetSessionId(proc) is int theirs && theirs != mine)
                    continue;

                string? launch = _runner.GetLaunchPath(proc);
                string? host   = WinePath.ToHostPath(launch, _runner.GetWinePrefix(proc));
                if (launch == null || !launch.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                candidates.Add(host != null && host != launch ? $"{launch}  →  {host}" : launch);
            }
            catch { }
        }

        _logService.Log($"Looked for processes under '{prefix}'. Windows executables running: " +
                        (candidates.Count == 0 ? "none." : string.Join(" | ", candidates.Distinct().Take(12))));
    }

    /// <summary>
    /// Whether a process is the game, given where its main module lives and the path it was launched
    /// with.
    ///
    /// Under Wine the main module is the loader, shared by every Wine process on the machine, so the
    /// launch path is the only thing that tells two games apart — and Wine reports it on a drive
    /// letter, which only the process's own prefix can turn back into a host path.
    /// </summary>
    internal static bool RunsFrom(string gameFolder, string? mainModule, string? launchPath, string? winePrefix = null)
    {
        if (Under(gameFolder, mainModule)) return true;

        return Under(gameFolder, WinePath.ToHostPath(launchPath, winePrefix));
    }

    private static bool Under(string prefix, string? path) =>
        path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    public Task OpenFolderAsync(string path)
    {
        if (string.IsNullOrEmpty(path)) return Task.CompletedTask;
        var candidate = path;
        while (!string.IsNullOrEmpty(candidate) && !Directory.Exists(candidate))
            candidate = Path.GetDirectoryName(candidate) ?? "";
        if (string.IsNullOrEmpty(candidate)) return Task.CompletedTask;

        return HandToDesktop(candidate, $"Failed to open folder: {candidate}");
    }

    public Task OpenUrlAsync(string url)
    {
        if (string.IsNullOrEmpty(url)) return Task.CompletedTask;

        return HandToDesktop(url, $"Failed to open: {url}");
    }

    private Task HandToDesktop(string target, string whatFailed)
    {
        try { _runner.Start(DesktopOpen.CommandFor(target)); }
        catch (Exception ex) { _logService.LogError(whatFailed, ex); }

        return Task.CompletedTask;
    }
}
