using System;
using System.IO;
using System.Linq;
using System.Threading;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Tests.Support;

/// <summary>The clock a filesystem stamps changes with, which ticks more coarsely than it reads.</summary>
internal static class FileClock
{
    /// <summary>
    /// Returns an instant later than the change time of everything under
    /// <paramref name="directory"/>, so that whatever is written next is stamped later too.
    /// </summary>
    public static DateTime PastEverythingIn(string directory)
    {
        var newest = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                              .Select(FileFacts.ChangedAtUtc)
                              .Max() ?? DateTime.MinValue;

        DateTime now;
        while ((now = FileFacts.ClockOf(directory)) <= newest) Thread.Sleep(1);
        return now;
    }
}
