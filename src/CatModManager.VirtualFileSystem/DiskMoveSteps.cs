using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CatModManager.VirtualFileSystem;

public sealed class DiskMoveSteps : IMoveSteps
{
    private const int CrossDeviceLink = 18;
    private const int NotSameDevice = 17;
    private const int ReplaceExisting = 1;

    public bool TryRename(string source, string destination)
    {
        bool windows = OperatingSystem.IsWindows();
        bool renamed = windows
            ? MoveFileExW(source, destination, ReplaceExisting)
            : rename(source, destination) == 0;
        if (renamed) return true;

        int error = Marshal.GetLastPInvokeError();
        if (error == (windows ? NotSameDevice : CrossDeviceLink)) return false;

        throw new IOException(
            $"Could not move '{source}' to '{destination}': {Marshal.GetPInvokeErrorMessage(error)}");
    }

    public void Copy(string source, string destination) => File.Copy(source, destination);

    public void Delete(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else File.Delete(path);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileExW(string existingFileName, string newFileName, int flags);

    [DllImport("libc", EntryPoint = "rename", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int rename(string oldPath, string newPath);
}
