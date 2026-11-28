using System;
using System.Linq;
using System.Text;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>Says what an unmount that did not finish left behind, in words meant for the user.</summary>
public static class UnmountFailure
{
    private const int Listed = 5;

    /// <summary>The files an unmount could not put back, or null when the failure was something else.</summary>
    public static UnrevertedFilesException? Unreverted(Exception? ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is UnrevertedFilesException u) return u;
        return null;
    }

    public static string Describe(Exception ex)
    {
        if (Unreverted(ex) is not { } u)
            return $"Unmount did not finish: {ex.Message}";

        var text = new StringBuilder()
            .Append($"Everything was put back except {u.Files.Count} of {u.Total} file(s) in '{u.MountPoint}':\n");

        foreach (var f in u.Files.Take(Listed))
            text.Append($"  • {f.RelPath} — {f.Reason}\n");
        if (u.Files.Count > Listed)
            text.Append($"  • …and {u.Files.Count - Listed} more (see the log)\n");

        return text
            .Append("\nOnly those are still mounted there. Usually a program is still using them — ")
            .Append("close the game or tool you ran, then press Unmount again.")
            .ToString();
    }
}
