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
/// A game started through Steam does not belong to CMM's session, and on Linux it cannot: Steam has
/// a session of its own and everything it starts inherits that one. Whether the process is the game
/// is answered by where it runs from, and nothing else may overrule it.
/// </summary>
public class TheGameIsNotInOurSessionTests
{
    private static readonly string Game = Path.GetFullPath(Path.Combine("/games", "skyrim"));

    /// <summary>Reports where they are made, so a test does not race the thread pool for them.</summary>
    private sealed class Phases : IProgress<LaunchPhase>
    {
        public List<LaunchPhase> Seen { get; } = [];
        public void Report(LaunchPhase value) => Seen.Add(value);
    }

    /// <summary>
    /// Waiting for the game to close is not launching it, and it lasts as long as the session: a
    /// status left saying "launching" would say it for the whole evening.
    /// </summary>
    [Fact]
    public async Task TheSearchTurningIntoASessionIsReported()
    {
        var phases = new Phases();

        await new ProcessService(new MockLogService(), Running(null, null), clock: new VirtualClock())
            .StartProcessAsync("steam", "", false, waitForChildren: true, watchFolder: Game,
                               phase: phases);

        Assert.Equal([LaunchPhase.LookingForTheGame, LaunchPhase.Playing], phases.Seen);
    }

    private static async Task<ProcessRunResult> Search(IProcessRunner runner) =>
        await new ProcessService(new MockLogService(), runner, clock: new VirtualClock())
            .StartProcessAsync("steam", "-applaunch 489830", false,
                               waitForChildren: true, watchFolder: Game);

    /// <summary>
    /// The game appears once and is gone afterwards, which is what a process that exited does. A
    /// double that answers with it forever is a game that never ends.
    /// </summary>
    private static IProcessRunner Running(int? mySession, int? itsSession)
    {
        var runner = Substitute.For<IProcessRunner>();
        var game   = new Process();
        int polls  = 0;

        runner.Start(Arg.Any<ProcessStartInfo>()).Returns(new Process());
        runner.GetProcesses().Returns(_ => polls++ == 0 ? [game] : Array.Empty<Process>());
        runner.GetMainModuleFileName(Arg.Any<Process>()).Returns(Path.Combine(Game, "SkyrimSE.exe"));
        runner.WaitForExitAsync(Arg.Any<Process>()).Returns(Task.CompletedTask);
        runner.GetSessionId(Arg.Any<Process>()).Returns(ci => ci.Arg<Process>() == game ? itsSession : mySession);

        return runner;
    }

    [Fact]
    public async Task WhereThereAreNoSessionsTheGameIsStillTheGame()
    {
        Assert.True((await Search(Running(null, null))).GameObserved);
    }

    /// <summary>Windows has logon sessions, and another user's copy of the game is not this one.</summary>
    [Fact]
    public async Task ASessionThatExistsAndDiffersRulesTheProcessOut()
    {
        Assert.False((await Search(Running(1, 2))).GameObserved);
    }

    /// <summary>
    /// The number Linux answers with is the POSIX session, which says who started the process rather
    /// than who is logged in. Reading it there is what lost every Proton launch.
    /// </summary>
    [Fact]
    public void TheDefaultRunnerReportsNoSessionAwayFromWindows()
    {
        if (OperatingSystem.IsWindows()) return;

        Assert.Null(new DefaultProcessRunner().GetSessionId(Process.GetCurrentProcess()));
    }
}
