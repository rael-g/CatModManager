using System;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Core.Services;

/// <summary>
/// Where waiting comes from, and what time it is afterwards.
///
/// The two belong together: code that waits also decides whether a deadline has passed, and a test
/// that can skip the waiting but not the clock still has to spend the deadline in real seconds.
/// </summary>
public interface IClock
{
    DateTime UtcNow { get; }

    Task Delay(TimeSpan duration, CancellationToken ct = default);
}

/// <summary>Real time, spent at the usual rate.</summary>
public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;

    public Task Delay(TimeSpan duration, CancellationToken ct = default) => Task.Delay(duration, ct);
}
