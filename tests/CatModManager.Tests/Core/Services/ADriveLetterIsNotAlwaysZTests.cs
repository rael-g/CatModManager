using System;
using System.IO;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// A game in the default Steam library runs from Z:, the host root, and was the only kind ever
/// recognised. A second library gets a drive letter of its own — Starfield reported
/// <c>S:\common\Starfield\Starfield.exe</c> — and the letter means nothing without the prefix that
/// assigned it.
/// </summary>
[Integration]
public class ADriveLetterIsNotAlwaysZTests : IDisposable
{
    private readonly string _prefix = Path.Combine(Path.GetTempPath(), "cmm-pfx-" + Guid.NewGuid().ToString("N"));
    private readonly string _library;

    public ADriveLetterIsNotAlwaysZTests()
    {
        _library = Path.Combine(_prefix, "library", "steamapps");
        Directory.CreateDirectory(_library);
        Directory.CreateDirectory(Path.Combine(_prefix, "dosdevices"));
    }

    private void AssignTheLibraryItsLetter() =>
        Directory.CreateSymbolicLink(Path.Combine(_prefix, "dosdevices", "s:"), _library);

    public void Dispose() => Directory.Delete(_prefix, true);

    [UnixFact("a Wine prefix maps drive letters with symbolic links.")]
    public void ALetterTheDosdevicesKnowsResolvesToWhatItPointsAt()
    {
        AssignTheLibraryItsLetter();

        Assert.Equal($"{_library}/common/Starfield/Starfield.exe",
                     WinePath.ToHostPath(@"S:\common\Starfield\Starfield.exe", _prefix));
    }

    /// <summary>The host root needs no prefix, which is why the default library always worked.</summary>
    [Fact]
    public void ZStillAnswersOnItsOwn()
    {
        Assert.Equal("/home/raelg/game.exe", WinePath.ToHostPath(@"Z:\home\raelg\game.exe"));
    }

    /// <summary>Wine reports the long-path form for some processes, and it is the same path.</summary>
    [Fact]
    public void TheLongPathFormIsTheSamePath()
    {
        Assert.Equal("/home/raelg/xalia.exe", WinePath.ToHostPath(@"\\?\Z:\home\raelg\xalia.exe"));
    }

    /// <summary>
    /// A letter this prefix never assigned is not a host path. Guessing one would match a game
    /// against another prefix's library, which is the same letter pointing somewhere else.
    /// </summary>
    [UnixFact("a Wine prefix maps drive letters with symbolic links.")]
    public void ALetterTheDosdevicesDoesNotKnowIsNotAPath()
    {
        AssignTheLibraryItsLetter();

        Assert.Null(WinePath.ToHostPath(@"D:\common\Starfield\Starfield.exe", _prefix));
        Assert.Null(WinePath.ToHostPath(@"S:\common\Starfield\Starfield.exe"));
    }

    /// <summary>C: is inside the prefix, and what is in it is not the host's.</summary>
    [UnixFact("a Wine prefix maps drive letters with symbolic links.")]
    public void WindowsOwnFilesResolveInsideThePrefix()
    {
        Directory.CreateSymbolicLink(Path.Combine(_prefix, "dosdevices", "c:"),
                                     Path.Combine(_prefix, "drive_c"));
        Directory.CreateDirectory(Path.Combine(_prefix, "drive_c"));

        Assert.Equal(Path.Combine(_prefix, "drive_c") + "/windows/system32/steam.exe",
                     WinePath.ToHostPath(@"c:\windows\system32\steam.exe", _prefix));
    }
}
