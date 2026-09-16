using System;
using System.Threading.Tasks;
using CatModManager.Theme;
using Xunit;

namespace CatModManager.Tests.Ui;

/// <summary>
/// What happens to an exception thrown inside an event handler.
///
/// The signature the framework forces on a handler — <c>async void</c> — has nowhere to return one:
/// after the first <c>await</c> it is raised on the thread pool, where unhandled means the process
/// ends. That is how installing an unreadable archive closed the window with no message.
/// </summary>
[Collection("CmmHandler")]
public class AHandlerThatFailsDoesNotKillTheAppTests : IDisposable
{
    public void Dispose() => CmmHandler.Report = null;

    [Fact]
    public async Task AFailureAfterTheFirstAwaitIsReported()
    {
        var reported = new TaskCompletionSource<(string Handler, Exception Error)>();
        CmmHandler.Report = (handler, error) => reported.TrySetResult((handler, error));

        CmmHandler.Run(async () =>
        {
            await Task.Yield();
            throw new InvalidOperationException("the archive could not be read");
        });

        var (name, failure) = await reported.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(nameof(AFailureAfterTheFirstAwaitIsReported), name);
        Assert.Equal("the archive could not be read", failure.Message);
    }

    /// <summary>
    /// Thrown before any <c>await</c>, the exception would otherwise unwind straight into the
    /// framework's event dispatch — a different path to the same dead window.
    /// </summary>
    [Fact]
    public async Task AFailureBeforeAnyAwaitIsReportedToo()
    {
        var reported = new TaskCompletionSource<Exception>();
        CmmHandler.Report = (_, error) => reported.TrySetResult(error);

        CmmHandler.Run(() => throw new InvalidOperationException("no data context"));

        Assert.Equal("no data context",
            (await reported.Task.WaitAsync(TimeSpan.FromSeconds(5))).Message);
    }

    /// <summary>
    /// Nothing wires the report up in a test host, and a handler failing then must still not be
    /// fatal — swallowing is the same trade every handler was already making on its own.
    /// </summary>
    [Fact]
    public async Task AFailureWithNowhereToReportIsStillNotFatal()
    {
        CmmHandler.Report = null;

        CmmHandler.Run(async () =>
        {
            await Task.Yield();
            throw new InvalidOperationException("nobody is listening");
        });

        await Task.Delay(200);
    }
}
