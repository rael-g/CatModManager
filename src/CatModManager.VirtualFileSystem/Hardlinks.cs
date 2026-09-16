using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CatModManager.VirtualFileSystem;

/// <summary>
/// Hard links, and the question a mount point has to answer before it is accepted: can the mods and
/// the folder they deploy into hold a link between them at all.
/// </summary>
public static class Hardlinks
{
    private const int ErrorNotSameDevice = 17;
    private const int EXDEV = 18;

    /// <summary>
    /// Links <paramref name="destination"/> to <paramref name="source"/>, or reports the platform
    /// error that stopped it.
    /// </summary>
    internal static bool TryLink(string source, string destination, out int error)
    {
        error = 0;

        if (OperatingSystem.IsWindows())
        {
            if (CreateHardLinkW(destination, source, IntPtr.Zero)) return true;
        }
        else if (link(source, destination) == 0) return true;

        error = Marshal.GetLastWin32Error();
        return false;
    }

    /// <summary>
    /// Whether the error says the two paths are on different filesystems. The number differs by
    /// platform and collides: 17 is that answer on Windows and <c>EEXIST</c> on Linux.
    /// </summary>
    internal static bool IsCrossDevice(int error) =>
        error == (OperatingSystem.IsWindows() ? ErrorNotSameDevice : EXDEV);

    /// <summary>
    /// Whether a file in <paramref name="sourceDirectory"/> can be hard-linked into
    /// <paramref name="destinationDirectory"/>. Measured by making one, not inferred from where the
    /// paths appear to sit — a bind mount, a subvolume and a symlinked home all lie about that.
    ///
    /// Only a cross-device answer we actually observed counts as no. A probe that could not run —
    /// no permission, a read-only folder, a path that does not exist yet — answers yes, because
    /// refusing a mount point on a question we failed to ask is worse than falling back to a copy.
    /// </summary>
    public static bool CanLinkBetween(string? sourceDirectory, string? destinationDirectory)
    {
        string? from = NearestExisting(sourceDirectory);
        string? to   = NearestExisting(destinationDirectory);
        if (from == null || to == null) return true;

        string probe  = Path.Combine(from, $".cmm-link-probe-{Guid.NewGuid():N}");
        string target = Path.Combine(to,   $".cmm-link-probe-{Guid.NewGuid():N}");

        try
        {
            File.WriteAllBytes(probe, []);

            if (TryLink(probe, target, out int error)) return true;
            return !IsCrossDevice(error);
        }
        catch
        {
            return true;
        }
        finally
        {
            Discard(target);
            Discard(probe);
        }
    }

    private static string? NearestExisting(string? path)
    {
        var candidate = path;
        while (!string.IsNullOrEmpty(candidate) && !Directory.Exists(candidate))
            candidate = Path.GetDirectoryName(candidate);

        return string.IsNullOrEmpty(candidate) ? null : candidate;
    }

    private static void Discard(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(
        string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("libc", EntryPoint = "link", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int link(string oldpath, string newpath);
}
