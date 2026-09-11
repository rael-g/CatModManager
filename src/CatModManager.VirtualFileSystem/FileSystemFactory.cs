using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CatModManager.VirtualFileSystem;

public static class FileSystemFactory
{
    /// <summary>
    /// Picks how mods get deployed to <paramref name="targetPath"/>. Hard links, everywhere.
    ///
    /// One driver on every platform, which is what keeps the promise the same everywhere. NTFS
    /// refuses FUSE mounts anyway, and a Windows game library on NTFS played through Proton is the
    /// common Linux setup.
    ///
    /// <paramref name="targetPath"/> is unused, and kept so a driver that does need it can be
    /// slotted in without touching the callers.
    /// </summary>
    /// <param name="targetPath">Where mods will be deployed. Unused by the hard link driver.</param>
    /// <param name="log">Where the driver reports what it decided not to touch.</param>
    /// <param name="onAppeared">Where it hands what the session left in the game folder.</param>
    public static IFileSystemDriver CreateDriver(
        IHardlinkStateStore stateStore, string? targetPath = null, Action<string>? log = null,
        Action<MountAftermath>? onAppeared = null)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ||
            RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return new HardlinkDriver(stateStore, log, onAppeared);

        throw new PlatformNotSupportedException("No file system driver available for this platform.");
    }

    /// <summary>
    /// The driver that cleans up after a crash, on every platform.
    ///
    /// It must be one that holds persistent state — the deployed links and their backups, in
    /// IHardlinkStateStore — so that a fresh instance with nothing in memory can still load and
    /// revert all of it. A driver whose Unmount() returns early when it never mounted anything
    /// would make recovery a silent no-op.
    /// </summary>
    public static HardlinkDriver CreateCrashRecoveryDriver(
        IHardlinkStateStore stateStore, Action<string>? log = null,
        Action<MountAftermath>? onAppeared = null) =>
        new HardlinkDriver(stateStore, log, onAppeared);

    /// <summary>
    /// The filesystem type backing <paramref name="path"/>, found by walking up to the nearest
    /// existing directory and matching it against the longest mount point in /proc/mounts.
    /// Returns null when it cannot be determined.
    ///
    /// Kept after the FUSE driver was retired because it is the only thing that can name the
    /// filesystem in a diagnostic — a hard link failure across a device boundary reads as a bare
    /// "Invalid cross-device link" otherwise.
    /// </summary>
    internal static string? GetFilesystemType(string path)
    {
        try
        {
            string? dir = Path.GetFullPath(path);
            while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                dir = Path.GetDirectoryName(dir);
            if (string.IsNullOrEmpty(dir)) return null;

            string? bestType = null;
            int bestLength = -1;

            foreach (var line in File.ReadLines("/proc/mounts"))
            {
                // device  mountpoint  fstype  options  dump  pass
                var parts = line.Split(' ');
                if (parts.Length < 3) continue;

                // /proc/mounts octal-escapes spaces and other specials in the mount point.
                string mountPoint = parts[1].Replace(@"\040", " ");
                string fsType = parts[2];

                bool covers = dir.Equals(mountPoint, StringComparison.Ordinal)
                              || (mountPoint == "/" )
                              || dir.StartsWith(
                                     mountPoint.EndsWith('/') ? mountPoint : mountPoint + "/",
                                     StringComparison.Ordinal);

                if (covers && mountPoint.Length > bestLength)
                {
                    bestLength = mountPoint.Length;
                    bestType = fsType;
                }
            }

            return bestType;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Human-readable filesystem name for a path, for log and error messages.</summary>
    internal static string DescribeFilesystem(string? path) =>
        (path == null ? null : GetFilesystemType(path)) ?? "an unknown filesystem";
}
