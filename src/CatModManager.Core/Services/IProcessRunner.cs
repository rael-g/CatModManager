using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace CatModManager.Core.Services;

/// <summary>
/// Abstraction for starting and querying system processes, enabling unit testing of ProcessService.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Starts the process and returns it, or throws when it cannot be started.
    ///
    /// Replaced a <c>Task&lt;bool&gt; StartAsync</c> that waited for the process to exit and then
    /// reported success on the strength of <c>Process.Start</c> having returned non-null. Both
    /// halves were wrong: waiting meant an external tool held the caller for as long as the user
    /// kept it open, and ignoring the exit meant a launcher that failed still reported success.
    /// Whether to wait is the caller's decision, and it is made in ProcessService.
    /// </summary>
    Process? Start(ProcessStartInfo info);

    Process[] GetProcesses();
    Task WaitForExitAsync(Process process);
    string? GetMainModuleFileName(Process process);

    /// <summary>
    /// The path the process was launched with, or null when it cannot be read.
    ///
    /// Under Wine this is the only place the game appears: the main module is the Wine loader, the
    /// same one for every game. The path comes back in Wine's own form — see
    /// <see cref="PluginSdk.WinePath"/>.
    /// </summary>
    string? GetLaunchPath(Process process);

    /// <summary>The process's exit code, or null when it cannot be read.</summary>
    int? GetExitCode(Process process);

    /// <summary>
    /// The Wine prefix a process runs in, or null when it is not running in one.
    ///
    /// Needed to read <see cref="PluginSdk.WinePath"/>: every drive letter but <c>Z:</c> means
    /// whatever that prefix says it means, and one machine has many.
    /// </summary>
    string? GetWinePrefix(Process process);

    /// <summary>
    /// The logon session a process belongs to, or null where there is no such thing.
    ///
    /// Only Windows has one. The number Linux reports under the same name is the POSIX session, set
    /// by <c>setsid</c> and inherited from whoever started the process: Steam has its own, so a game
    /// launched through it never shares CMM's, and comparing the two rejects every game there is.
    /// </summary>
    int? GetSessionId(Process process);
}

public class DefaultProcessRunner : IProcessRunner
{
    public Process? Start(ProcessStartInfo info) => Process.Start(info);

    public Process[] GetProcesses() => Process.GetProcesses();

    public Task WaitForExitAsync(Process process) => process.WaitForExitAsync();

    public string? GetMainModuleFileName(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch { return null; }
    }

    public int? GetExitCode(Process process)
    {
        try { return process.ExitCode; }
        catch { return null; }
    }

    public int? GetSessionId(Process process)
    {
        if (!OperatingSystem.IsWindows()) return null;

        try { return process.SessionId; }
        catch { return null; }
    }

    public string? GetLaunchPath(Process process)
    {
        if (OperatingSystem.IsWindows()) return null;

        try
        {
            var argv = File.ReadAllText($"/proc/{process.Id}/cmdline").Split('\0');
            return argv.Length == 0 || argv[0].Length == 0 ? null : argv[0];
        }
        catch { return null; }
    }

    /// <summary>
    /// Read out of the process's own environment. Proton sets <c>STEAM_COMPAT_DATA_PATH</c> and Wine
    /// sets <c>WINEPREFIX</c>; the launching CMM's own environment would answer for the wrong game,
    /// or for no game at all.
    /// </summary>
    public string? GetWinePrefix(Process process)
    {
        if (OperatingSystem.IsWindows()) return null;

        try
        {
            foreach (var entry in File.ReadAllText($"/proc/{process.Id}/environ").Split('\0'))
            {
                if (entry.StartsWith("WINEPREFIX=", StringComparison.Ordinal))
                    return entry["WINEPREFIX=".Length..];

                if (entry.StartsWith("STEAM_COMPAT_DATA_PATH=", StringComparison.Ordinal))
                    return Path.Combine(entry["STEAM_COMPAT_DATA_PATH=".Length..], "pfx");
            }
        }
        catch { }

        return null;
    }
}
