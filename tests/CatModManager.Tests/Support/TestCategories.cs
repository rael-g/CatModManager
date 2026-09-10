using System.Collections.Generic;

namespace CatModManager.Tests.Support;

/// <summary>
/// Trait values understood by <c>dotnet test --filter</c>.
///
/// <c>--filter Category!=platform</c> is the suite that must report <b>zero</b> skipped tests on any
/// machine. A skip that shows up in every run stops being read, and a skip nobody reads is how a
/// test goes back to hiding a defect.
/// </summary>
public static class TestCategories
{
    /// <summary>
    /// Only means anything on one operating system, so it is skipped on the others. Carried by
    /// <see cref="WindowsFactAttribute"/> and <see cref="UnixFactAttribute"/> — never written by
    /// hand, so a test cannot claim to be portable and skip anyway.
    /// </summary>
    public static readonly IReadOnlyCollection<KeyValuePair<string, string>> Platform =
        [new("Category", "platform")];
}
