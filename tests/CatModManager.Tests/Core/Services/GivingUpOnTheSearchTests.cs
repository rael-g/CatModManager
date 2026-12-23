using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// The search for the game has a deadline, and a deadline is a guess: a first Proton start compiles
/// shaders for as long as it takes. Pressing LAUNCH again is how the user says the guess was wrong,
/// so the search has to be abandonable while it runs.
/// </summary>
public class GivingUpOnTheSearchTests
{
    private static ProcessService Service(IProcessRunner runner) =>
        new(new MockLogService(), runner, clock: new VirtualClock());

    /// <summary>
    /// Cancelling throws rather than returning "never seen". The two mean opposite things to the
    /// caller: one leaves the mount to the launch that took over, the other reports to the user that
    /// the game never appeared.
    /// </summary>
    [Fact]
    public async Task AbandoningTheSearchIsNotTheSameAsNotFindingTheGame()
    {
        var runner = Substitute.For<IProcessRunner>();
        runner.Start(Arg.Any<ProcessStartInfo>()).Returns(new Process());
        using var cts = new CancellationTokenSource();
        runner.GetProcesses().Returns(_ =>
        {
            cts.Cancel();
            return [];
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(runner).StartProcessAsync(
            "/games/skyrim/skse.exe", "", false, waitForChildren: true, watchFolder: "/games/skyrim",
            ct: cts.Token));
    }

    /// <summary>
    /// Nobody cancelling is the ordinary case, and it still has to end on its own: a window that
    /// only ever ended by cancellation would hold the launch open forever.
    /// </summary>
    [Fact]
    public async Task AWindowNobodyCancelsStillExpires()
    {
        var runner = Substitute.For<IProcessRunner>();
        runner.Start(Arg.Any<ProcessStartInfo>()).Returns(new Process());
        runner.GetProcesses().Returns([]);

        var service = new ProcessService(new MockLogService(), runner, clock: new VirtualClock());

        var run = await service.StartProcessAsync(
            "/games/skyrim/skse.exe", "", false, waitForChildren: true, watchFolder: "/games/skyrim");

        Assert.True(run.Started);
        Assert.False(run.GameObserved);
    }
}
