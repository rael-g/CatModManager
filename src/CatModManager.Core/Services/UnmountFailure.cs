using System;
using System.Linq;
using System.Text;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>Says what an unmount that did not finish left behind, in words meant for the user.</summary>
public static class UnmountFailure
{
    private const int Listed = 5;

    public static string Describe(Exception ex)
    {
        var failures = ex is AggregateException several ? several.InnerExceptions : [ex];
        var unreverted = failures.OfType<UnrevertedFilesException>().ToList();
        var rest = failures.Where(f => f is not UnrevertedFilesException).Select(f => f.Message).ToList();

        if (unreverted.Count == 0)
            return $"Unmount did not finish: {string.Join("\n", rest)}";

        var text = new StringBuilder();
        if (unreverted is [var only] && rest.Count == 0)
            text.Append($"Everything was put back except {only.Files.Count} of {only.Total} file(s) in '{only.MountPoint}':\n");
        else
            text.Append("Everything was put back except the following.\n");

        foreach (var u in unreverted)
        {
            if (unreverted.Count > 1 || rest.Count > 0)
                text.Append($"\n{u.Files.Count} of {u.Total} file(s) in '{u.MountPoint}':\n");

            foreach (var f in u.Files.Take(Listed))
                text.Append($"  • {f.RelPath}: {f.Reason}\n");
            if (u.Files.Count > Listed)
                text.Append($"  • …and {u.Files.Count - Listed} more (see the log)\n");
        }

        foreach (var message in rest)
            text.Append('\n').Append(message).Append('\n');

        return text
            .Append("\nOnly those are still mounted. Usually a program is still using them: ")
            .Append("close the game or tool you ran, then press Unmount again.")
            .ToString();
    }
}
