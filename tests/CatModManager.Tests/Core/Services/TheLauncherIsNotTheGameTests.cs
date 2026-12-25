using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// A launcher runs from the game's own folder and quits the moment it has handed over. Treating its
/// exit as the end of the session unmounted Skyrim while its window was still coming up.
/// </summary>
public class TheLauncherIsNotTheGameTests
{
    private static readonly string Game = Path.GetFullPath(Path.Combine("/games", "skyrim"));

    private readonly Process _launcher = new();
    private readonly Process _game     = new();

    /// <summary>
    /// Answers with the launcher first and the game afterwards, both from the game folder, with
    /// nothing running in between — which is the gap the watch used to take for the end.
    /// </summary>
    private IProcessRunner HandsOver(params Process[][] sightings)
    {
        var runner = Substitute.For<IProcessRunner>();
        int nth = 0;

        runner.Start(Arg.Any<ProcessStartInfo>()).Returns(new Process());
        runner.GetMainModuleFileName(Arg.Any<Process>()).Returns(Path.Combine(Game, "SkyrimSE.exe"));
        runner.WaitForExitAsync(Arg.Any<Process>()).Returns(Task.CompletedTask);
        runner.GetProcesses().Returns(_ => nth < sightings.Length ? sightings[nth++] : []);

        return runner;
    }

    private static Task<ProcessRunResult> Watch(
        IProcessRunner runner, IProgress<LaunchPhase>? phase = null, string? folder = null) =>
        new ProcessService(new MockLogService(), runner, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(20),
                           new VirtualClock())
            .StartProcessAsync(Path.Combine(Game, "skse.exe"), "", false,
                               waitForChildren: true, watchFolder: folder ?? Game, phase: phase);

    /// <summary>
    /// The phase is reported once. The user is playing from the first sighting to the last exit, and
    /// a status that flapped back to "looking for the game" mid-session would be lying twice.
    /// </summary>
    [Fact]
    public async Task TheGameAppearingAfterTheLauncherIsWaitedFor()
    {
        var runner = HandsOver([_launcher], [], [_game]);

        var phases = new List<LaunchPhase>();
        var result = await Watch(runner, new InlineProgress<LaunchPhase>(phases.Add));

        Assert.True(result.GameObserved);
        await runner.Received().WaitForExitAsync(_game);
        Assert.Equal([LaunchPhase.LookingForTheGame, LaunchPhase.Playing], phases);
    }

    /// <summary>The session does end. Nothing following the game is what says so.</summary>
    [Fact]
    public async Task NothingComingBackEndsTheWait()
    {
        Assert.True((await Watch(HandsOver([_game]))).GameObserved);
    }

    /// <summary>The folder is what the user typed, which need not be how a running process spells it.</summary>
    [Theory]
    [InlineData("/games/skyrim/")]
    [InlineData("/games//skyrim")]
    [InlineData("/games/other/../skyrim")]
    public async Task AFolderSpelledAnotherWayIsTheSameFolder(string typed)
    {
        Assert.True((await Watch(HandsOver([_game]), folder: typed)).GameObserved);
    }

    /// <summary>Never having seen one is still not a session that ended.</summary>
    [Fact]
    public async Task AFolderNothingRunsFromIsStillNotObserved()
    {
        Assert.False((await Watch(HandsOver())).GameObserved);
    }
}
