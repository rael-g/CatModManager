using System;
using System.IO;

namespace CatModManager.Tests.Support;

/// <summary>
/// Makes the operating system refuse to delete a file until disposed: a folder without write
/// permission, or on Windows a handle that shares nothing. Has no effect for root.
/// </summary>
public sealed class Stuck : IDisposable
{
    private readonly FileStream? _handle;
    private readonly string _folder;
    private readonly UnixFileMode _mode;

    public Stuck(string file)
    {
        _folder = Path.GetDirectoryName(file)!;

        if (OperatingSystem.IsWindows())
        {
            _handle = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            return;
        }

        _mode = File.GetUnixFileMode(_folder);
        File.SetUnixFileMode(_folder, _mode & ~(UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite));
    }

    public void Dispose()
    {
        _handle?.Dispose();
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_folder, _mode);
    }
}
