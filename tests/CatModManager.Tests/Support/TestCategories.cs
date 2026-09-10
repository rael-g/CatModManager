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

    /// <summary>Reaches the filesystem or a database. Carried by <see cref="IntegrationAttribute"/>.</summary>
    public static readonly IReadOnlyCollection<KeyValuePair<string, string>> Integration =
        [new("Category", "integration")];
}

/// <summary>
/// Marks a test class whose tests reach the filesystem or a database, rather than exercising a type
/// against fakes. <c>--filter Category!=integration</c> is then the suite that runs on nothing but
/// memory.
///
/// Kept honest by <c>TestCategoriesAreDeclaredTests</c>, which reads the sources: a class that starts
/// touching disk and forgets this attribute fails the build, and so does one that keeps it after the
/// disk access is gone.
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Class, Inherited = false)]
public sealed class IntegrationAttribute : System.Attribute, Xunit.v3.ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => TestCategories.Integration;
}
