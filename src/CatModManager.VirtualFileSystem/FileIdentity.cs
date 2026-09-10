using System;
using System.Runtime.InteropServices;

namespace CatModManager.VirtualFileSystem;

/// <summary>
/// Which file on disk a name currently points at: the device and inode on Linux, the volume serial
/// and file index on Windows. Two names sharing an identity are two names for one file; a name whose
/// identity changed since it was recorded is holding a different file than it used to.
///
/// Null means "cannot tell" — the file is gone, the platform has no answer, or the call failed.
/// A caller must never read null as "different", because the actions taken on "different" are
/// destructive.
/// </summary>
public static class FileIdentity
{
    public static string? Of(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WindowsIdentity(path);
            if (OperatingSystem.IsLinux())   return LinuxIdentity(path);
        }
        catch { }

        return null;
    }

    // ── Linux ────────────────────────────────────────────────────────────────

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

    private const int  AtFdCwd   = -100;
    private const uint StatxIno  = 0x00000100;

    /// <summary>
    /// The three fields of <c>struct statx</c> that identify a file, at their kernel-defined offsets.
    /// The struct is 256 bytes and the kernel writes all of it.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx
    {
        [FieldOffset(32)]  public ulong Ino;
        [FieldOffset(136)] public uint  DevMajor;
        [FieldOffset(140)] public uint  DevMinor;
    }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int statx(int dirfd, string pathname, int flags, uint mask, out Statx buf);

    // ── Windows ──────────────────────────────────────────────────────────────

    private static string? WindowsIdentity(string path)
    {
        // FILE_READ_ATTRIBUTES only, and sharing everything: identifying a file must never be the
        // thing that locks it out from under whatever else is reading it.
        using var handle = CreateFileW(
            path, FileReadAttributes, FileShareAll, IntPtr.Zero,
            OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);

        if (handle.IsInvalid) return null;
        if (!GetFileInformationByHandle(handle, out var info)) return null;

        ulong index = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
        return $"win:{info.VolumeSerialNumber}:{index}";
    }

    private const uint FileReadAttributes      = 0x0080;
    private const uint FileShareAll            = 0x0001 | 0x0002 | 0x0004; // read | write | delete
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
