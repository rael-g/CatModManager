using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CatModManager.PluginSdk;

/// <summary>
/// Handing a URL or a folder to whatever the desktop uses to open it.
///
/// Not the same thing as <c>Process.Start(url) { UseShellExecute = true }</c>, which is what every
/// caller reached for and which opens nothing at all inside a distrobox container: there is no
/// desktop session in there for xdg-open to talk to, and the failure is silent — the call succeeds
/// and no window appears.
/// </summary>
public static class DesktopOpen
{
    /// <summary>
    /// The command that opens <paramref name="target"/>, built but not started, for a caller that
    /// starts processes through something of its own.
    /// </summary>
    public static ProcessStartInfo CommandFor(string target)
    {
        var info = new ProcessStartInfo { FileName = target, UseShellExecute = true };

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            info.FileName = "explorer.exe";
            info.ArgumentList.Add(target);
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            info.FileName = "xdg-open";
            info.ArgumentList.Add(target);

            if (ContainerEnvironment.IsInsideContainer)
            {
                info.ArgumentList.Insert(0, info.FileName);
                info.FileName = ContainerEnvironment.HostExecCommand;
            }
        }

        return info;
    }

    /// <summary>Opens it.</summary>
    /// <returns>What went wrong, or null when the command started.</returns>
    public static string? Try(string target)
    {
        if (string.IsNullOrEmpty(target)) return "Nothing to open.";

        try
        {
            Process.Start(CommandFor(target));
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
