using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// An external tool is handed over and not waited on, so the only answer the caller gets is
/// "started". Starting is not running: the program that exits by itself a moment later launched
/// successfully and is nowhere on screen, and without the exit code nothing anywhere says so.
/// </summary>
public class AToolThatDiesOnItsOwnTests
{
    private static (ProcessService service, IProcessRunner runner, List<string> log) Build(int exitCode)
    {
        var lines = new List<string>();
        var log = new MockLogService();
        log.OnLog += e => lines.Add(e.Text);

        var runner = Substitute.For<IProcessRunner>();
        runner.Start(Arg.Any<ProcessStartInfo>()).Returns(new Process());
        runner.WaitForExitAsync(Arg.Any<Process>()).Returns(Task.CompletedTask);
        runner.GetExitCode(Arg.Any<Process>()).Returns(exitCode);

        return (new ProcessService(log, runner), runner, lines);
    }

    [Fact]
    public async Task ItsExitCodeReachesTheLog()
    {
        var (service, _, log) = Build(exitCode: 127);

        var run = await service.StartProcessAsync("/tools/bodyslide.exe", "", false, waitForChildren: false);
        await run.Exited!;

        Assert.Contains(log, m => m.Contains("ERROR") && m.Contains("bodyslide.exe") && m.Contains("127"));
    }

    [Fact]
    public async Task AToolTheUserClosedNormallySaysNothing()
    {
        var (service, _, log) = Build(exitCode: 0);

        var run = await service.StartProcessAsync("/tools/bodyslide.exe", "", false, waitForChildren: false);
        await run.Exited!;

        Assert.DoesNotContain(log, m => m.Contains("ERROR"));
    }
}
