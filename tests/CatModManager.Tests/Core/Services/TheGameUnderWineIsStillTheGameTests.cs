using CatModManager.Core.Services;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Which running process counts as the game, so that closing it unmounts.
///
/// The paths here are measured, not invented: a process launched through Wine reports
/// <c>/usr/lib/wine/x86_64-unix/wine-preloader</c> as its main module and its own path on the
/// <c>Z:</c> drive — even when Wine was handed a host path to begin with.
/// </summary>
public class TheGameUnderWineIsStillTheGameTests
{
    private const string GameDir = "/home/u/Steam/steamapps/common/Skyrim/";
    private const string WineLoader = "/usr/lib/wine/x86_64-unix/wine-preloader";

    [Fact]
    public void ANativeGameIsFoundByItsMainModule()
    {
        Assert.True(ProcessService.RunsFrom(GameDir, GameDir + "SkyrimSE", null));
    }

    /// <summary>
    /// The bug: every Wine process shares one loader, so matching on the main module alone found
    /// nothing, LAUNCH went back to normal with the game open, and closing it unmounted nothing.
    /// </summary>
    [Fact]
    public void AGameUnderWineIsFoundByThePathItWasLaunchedWith()
    {
        Assert.True(ProcessService.RunsFrom(
            GameDir, WineLoader,
            @"Z:\home\u\Steam\steamapps\common\Skyrim\SkyrimSE.exe"));
    }

    /// <summary>
    /// The other half, and the reason the launch path cannot simply be trusted: a second Wine game
    /// running at the same time is indistinguishable by main module, and must not be mistaken for
    /// this one.
    /// </summary>
    [Fact]
    public void AnotherWineGameRunningAtTheSameTimeIsNotThisGame()
    {
        Assert.False(ProcessService.RunsFrom(
            GameDir, WineLoader,
            @"Z:\home\u\Steam\steamapps\common\Fallout4\Fallout4.exe"));
    }

    /// <summary>
    /// A drive other than Z: is a folder inside the prefix, so its path says nothing about the host
    /// — and read as one it would collide with any game installed under a matching folder.
    /// </summary>
    [Fact]
    public void APathInsideThePrefixIsNotAHostPath()
    {
        Assert.False(ProcessService.RunsFrom(
            "/windows/system32/", WineLoader, @"C:\windows\system32\services.exe"));
    }

    [Fact]
    public void AProcessThatTellsUsNothingIsNotTheGame()
    {
        Assert.False(ProcessService.RunsFrom(GameDir, null, null));
    }
}
