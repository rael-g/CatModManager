using CatModManager.Tests.Support;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using NSubstitute;
using CatModManager.Core.Services;
namespace CatModManager.Tests.Core.Services;

[Integration]
public class ProcessServiceTests
{
    private readonly ILogService _logService;
    private readonly IProcessRunner _mockRunner;

    public ProcessServiceTests()
    {
        _logService = new MockLogService();
        _mockRunner = Substitute.For<IProcessRunner>();
    }

    [Fact]
    public async Task StartProcessAsync_ReturnsTrue_OnSuccess()
    {
        _mockRunner.Start(Arg.Any<ProcessStartInfo>()).Returns(new Process());
        var service = new ProcessService(_logService, _mockRunner);

        var result = await service.StartProcessAsync("test.exe", "", false, false);

        Assert.True(result);
        _mockRunner.Received(1).Start(Arg.Is<ProcessStartInfo>(i => i.FileName == "test.exe"));
    }

    [Fact]
    public async Task StartProcessAsync_ReturnsFalse_OnException()
    {
        _mockRunner.Start(Arg.Any<ProcessStartInfo>()).Returns(_ => throw new Exception("crash"));
        var service = new ProcessService(_logService, _mockRunner);

        var result = await service.StartProcessAsync("test.exe", "", false, false);

        Assert.False(result);
    }

    /// <summary>
    /// Starting a process is a syscall, and this method had no await before it — so it ran on
    /// whichever thread called it, which for the Launch button and for every external tool is the
    /// one drawing the window. The freeze was short and it was there on every launch.
    /// </summary>
    [Fact]
    public async Task StartProcessAsync_DoesNotSpawnOnTheCallingThread()
    {
        // Comparing thread ids was the obvious test and it flaked: the pool is free to hand Task.Run
        // the very thread that queued it. What the caller cares about is not being held, so hold the
        // spawn and check the call came back anyway.
        using var spawning = new System.Threading.ManualResetEventSlim();
        using var release  = new System.Threading.ManualResetEventSlim();

        _mockRunner.Start(Arg.Any<ProcessStartInfo>()).Returns(_ =>
        {
            spawning.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return new Process();
        });
        var service = new ProcessService(_logService, _mockRunner);

        var call = service.StartProcessAsync("test.exe", "", false, false);

        Assert.True(spawning.Wait(TimeSpan.FromSeconds(5)), "The spawn never started.");
        Assert.False(call.IsCompleted);

        release.Set();
        Assert.True(await call);
    }

    /// <summary>
    /// A launcher can outlive the game: `distrobox-enter -n steam -- steam -applaunch` *is* the
    /// Steam session. Waiting on it before looking for the game hangs the call for the rest of the
    /// session, so the call must come back on the watch window alone.
    /// </summary>
    [Fact]
    public async Task StartProcessAsync_Returns_EvenWhenTheLauncherNeverExits()
    {
        _mockRunner.Start(Arg.Any<ProcessStartInfo>()).Returns(new Process());
        _mockRunner.GetProcesses().Returns([]);   // no game ever appears either
        var service = new ProcessService(_logService, _mockRunner, TimeSpan.FromMilliseconds(300));

        var call = service.StartProcessAsync(
            Path.Combine(Path.GetTempPath(), "nowhere", "game.exe"), "", false, waitForChildren: true);

        var finished = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.True(finished == call, "StartProcessAsync hung waiting on the launcher.");

        var result = await call;
        Assert.True(result.Started);
        Assert.False(result.GameObserved);
    }

    /// <summary>
    /// An external tool is handed over, not waited on: blocking until the user closes it leaves the
    /// Tools tab reading "Launching BodySlide…" for as long as BodySlide is open.
    /// </summary>
    [Fact]
    public async Task StartProcessAsync_ForATool_ReturnsWithoutWaitingForItToClose()
    {
        _mockRunner.Start(Arg.Any<ProcessStartInfo>()).Returns(new Process());
        _mockRunner.WaitForExitAsync(Arg.Any<Process>()).Returns(new TaskCompletionSource().Task);

        // A watch window long enough that waiting on anything at all would blow the assertion.
        var service = new ProcessService(_logService, _mockRunner, TimeSpan.FromMinutes(5));

        var call = service.StartProcessAsync("wine", "game.exe", false, waitForChildren: false);
        var finished = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(5)));

        Assert.True(finished == call, "StartProcessAsync waited for the tool to exit.");
        Assert.True((await call).Started);
    }

    /// <summary>
    /// A command that is not installed has to be reported. It was not: with UseShellExecute the
    /// name went to the desktop's default handler, which produced a process and a success, so
    /// launching "wine" without wine installed logged nothing and claimed to have worked.
    /// </summary>
    [Fact]
    public async Task StartProcessAsync_DoesNotUseTheShell_SoAMissingCommandFails()
    {
        ProcessStartInfo? captured = null;
        _mockRunner.Start(Arg.Do<ProcessStartInfo>(i => captured = i)).Returns(new Process());
        var service = new ProcessService(_logService, _mockRunner);

        await service.StartProcessAsync("wine", "game.exe", runAsAdmin: false, waitForChildren: false);

        Assert.NotNull(captured);
        Assert.False(captured!.UseShellExecute);
    }

    [Fact]
    public async Task OpenFolderAsync_CallsRunner_WithExplorer()
    {
        var service = new ProcessService(_logService, _mockRunner);
        string current = Directory.GetCurrentDirectory();

        await service.OpenFolderAsync(current);

        _mockRunner.Received(1).Start(Arg.Is<ProcessStartInfo>(i => 
            i.FileName.Contains("explorer") || i.FileName.Contains("xdg-open") || i.FileName == current));
    }
}
