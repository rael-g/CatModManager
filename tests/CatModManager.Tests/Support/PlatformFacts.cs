using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;
using Xunit.v3;

namespace CatModManager.Tests.Support;

/// <summary>
/// A test that only means anything on Windows.
///
/// Use this instead of returning early from the body. An early return makes the test pass while
/// asserting nothing, so the run reports it as green and skipped-zero — the suite claims coverage
/// it does not have. This makes the runner say "skipped" out loud.
/// </summary>
public sealed class WindowsFactAttribute : FactAttribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => TestCategories.Platform;

    // The file and line are what makes a skipped test clickable in the runner. v3 asks a derived
    // attribute for them, and fills both in for free.
    public WindowsFactAttribute(
        string because,
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!OperatingSystem.IsWindows()) Skip = $"Windows only: {because}";
    }
}

/// <summary>
/// A test that only means anything away from Windows. Same reasoning as
/// <see cref="WindowsFactAttribute"/>.
/// </summary>
public sealed class UnixFactAttribute : FactAttribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => TestCategories.Platform;

    public UnixFactAttribute(
        string because,
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (OperatingSystem.IsWindows()) Skip = $"Unix only: {because}";
    }
}
