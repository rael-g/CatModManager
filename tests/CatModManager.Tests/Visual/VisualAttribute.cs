using System.Collections.Generic;

namespace CatModManager.Tests.Pictures;

/// <summary>
/// Marks tests whose result depends on the fonts of the machine. <c>--filter Category!=Visual</c>
/// leaves them out.
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Class, Inherited = false)]
public sealed class VisualAttribute : System.Attribute, Xunit.v3.ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() =>
        [new("Category", "Visual")];
}
