using System.Linq;
using System.Reflection;
using Xunit;
using Xunit.v3;

namespace CatModManager.Tests.Support;

public class SkippedTestsAreDeclaredPlatformTests
{
    /// <summary>
    /// Guards the one promise <c>--filter Category!=platform</c> makes: that suite reports zero
    /// skipped tests. A skip introduced by anything other than <see cref="WindowsFactAttribute"/> or
    /// <see cref="UnixFactAttribute"/> would leak into it and start the noise again.
    /// </summary>
    [Fact]
    public void NothingSkipsOutsideThePlatformCategory()
    {
        var offenders = typeof(SkippedTestsAreDeclaredPlatformTests).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .SelectMany(m => m.GetCustomAttributes()
                              .OfType<IFactAttribute>()
                              .Where(a => a.Skip != null && !Declares(a))
                              .Select(_ => $"{m.DeclaringType!.Name}.{m.Name}"))
            .ToList();

        Assert.Empty(offenders);
    }

    private static bool Declares(IFactAttribute attribute) =>
        attribute is ITraitAttribute trait &&
        trait.GetTraits().Any(t => t.Key == "Category" && t.Value == "platform");
}
