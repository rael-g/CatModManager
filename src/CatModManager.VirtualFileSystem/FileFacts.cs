using System;
using System.Runtime.InteropServices;

namespace CatModManager.VirtualFileSystem;

/// <summary>
/// The two things the deployment driver needs to know about a file and .NET does not expose: which
/// file a name currently points at, and when that file last became what it is.
///
/// Every answer is nullable, and null means "cannot tell" — the file is gone, the platform has no
/// answer, or the call failed. A caller must never read null as a positive answer, because the
/// actions taken on a positive answer are destructive.
/// </summary>
public static class FileFacts
{
    /// <summary>
    /// The device and inode on Linux, the volume serial and file index on Windows. Two names sharing
    /// an identity are two names for one file; a name whose identity changed since it was recorded
    /// is holding a different file than it used to.
    /// </summary>
    public static string? Identity(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WindowsIdentity(path);
            if (OperatingSystem.IsLinux())   return LinuxIdentity(path);
        }
        catch { }

        return null;
    }

    /// <summary>
    /// When the file or its record last changed: ctime on Linux, the ChangeTime of NTFS on Windows.
    /// Writing to it, adding or removing one of its hard links, renaming it and changing its
    /// attributes all move it, for every name the file has. Null where the volume keeps none.
    ///
    /// Not the write time, which a program is free to set to anything and which archive extraction
    /// routinely backdates.
    /// </summary>
    public static DateTime? ChangedAtUtc(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WindowsChangeTime(path);

            if (OperatingSystem.IsLinux() && statx(AtFdCwd, path, 0, StatxCtime, out var s) == 0)
                return DateTimeOffset.FromUnixTimeSeconds(s.CtimeSeconds).UtcDateTime
                       .AddTicks(s.CtimeNanoseconds / 100);
        }
        catch { }

        return null;
    }

    /// <summary>
    /// When the file arrived where it is, as near as the volume can tell: <see cref="ChangedAtUtc"/>,
    /// or the creation time on a Windows volume that keeps no change time.
    /// </summary>
    public static DateTime? ArrivedAtUtc(string path)
    {
        if (ChangedAtUtc(path) is { } changed) return changed;
        if (!OperatingSystem.IsWindows()) return null;

        try
        {
            var created = System.IO.File.GetCreationTimeUtc(path);
            return created > DateTime.FromFileTimeUtc(0) ? created : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// Now, as the filesystem under <paramref name="directory"/> would stamp it.
    ///
    /// Not <see cref="DateTime.UtcNow"/>: Linux stamps inodes from a coarse clock that trails the
    /// one .NET reads by up to a tick, so a file created moments after UtcNow was sampled carries an
    /// earlier timestamp and reads as older than the instant it came after. Asking the filesystem
    /// what time it thinks it is takes the question away.
    ///
    /// Falls back to UtcNow when nothing can be written there, which is the same guess as before
    /// and wrong by the same millisecond.
    /// </summary>
    public static DateTime ClockOf(string directory)
    {
        var probe = System.IO.Path.Combine(directory, $".cmm-{Guid.NewGuid():N}");
        try
        {
            using (System.IO.File.Create(probe)) { }
            return ArrivedAtUtc(probe) ?? DateTime.UtcNow;
        }
        catch { return DateTime.UtcNow; }
        finally { try { System.IO.File.Delete(probe); } catch { } }
    }

    /// <summary>
    /// statx rather than stat: <c>struct stat</c> is laid out differently per architecture and libc
    /// version, while <c>struct statx</c> is fixed-width and kernel-defined, so one declaration is
    /// correct on x64 and arm64 alike.
    /// </summary>
    private static string? LinuxIdentity(string path)
    {
        if (statx(AtFdCwd, path, 0, StatxIno, out var s) != 0) return null;
        return $"unix:{s.DevMajor}:{s.DevMinor}:{s.Ino}";
    }

    private const int  AtFdCwd    = -100;
    private const uint StatxIno   = 0x00000100;
    private const uint StatxCtime = 0x00000080;

    /// <summary>
    /// The fields of <c>struct statx</c> this code reads, at their kernel-defined offsets. The
    /// struct is 256 bytes and the kernel writes all of it.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx
    {
        [FieldOffset(32)]  public ulong Ino;
        [FieldOffset(96)]  public long  CtimeSeconds;
        [FieldOffset(104)] public uint  CtimeNanoseconds;
        [FieldOffset(136)] public uint  DevMajor;
        [FieldOffset(140)] public uint  DevMinor;
    }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int statx(int dirfd, string pathname, int flags, uint mask, out Statx buf);

    private static DateTime? WindowsChangeTime(string path)
    {
        using var handle = OpenForAttributes(path);

        if (handle.IsInvalid) return null;
        if (!GetFileInformationByHandleEx(handle, FileBasicInfoClass, out var info, Marshal.SizeOf<FileBasicInfo>()))
            return null;

        return info.ChangeTime > 0 ? DateTime.FromFileTimeUtc(info.ChangeTime) : null;
    }

    // FILE_READ_ATTRIBUTES only, and sharing everything: asking about a file must never be the thing
    // that locks it out from under whatever else is reading it.
    private static Microsoft.Win32.SafeHandles.SafeFileHandle OpenForAttributes(string path) =>
        CreateFileW(
            path, FileReadAttributes, FileShareAll, IntPtr.Zero,
            OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);

    private static string? WindowsIdentity(string path)
    {
        using var handle = OpenForAttributes(path);

        if (handle.IsInvalid) return null;
        if (!GetFileInformationByHandle(handle, out var info)) return null;

        ulong index = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
        return $"win:{info.VolumeSerialNumber}:{index}";
    }

    private const int  FileBasicInfoClass      = 0;
    private const uint FileReadAttributes      = 0x0080;
    private const uint FileShareRead           = 0x0001;
    private const uint FileShareWrite          = 0x0002;
    private const uint FileShareDelete         = 0x0004;
    private const uint FileShareAll            = FileShareRead | FileShareWrite | FileShareDelete;
    private const uint OpenExisting            = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(
        Microsoft.Win32.SafeHandles.SafeFileHandle hFile, int fileInformationClass,
        out FileBasicInfo lpFileInformation, int dwBufferSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(
        Microsoft.Win32.SafeHandles.SafeFileHandle hFile, out ByHandleFileInformation lpFileInformation);
}
