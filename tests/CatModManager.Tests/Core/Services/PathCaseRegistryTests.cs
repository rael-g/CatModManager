using Xunit;
using CatModManager.Core.Services;

namespace CatModManager.Tests.Core.Services;

public class PathCaseRegistryTests
{
    [Fact]
    public void TheFirstSpellingOfASegmentIsTheOneEveryLaterPathGets()
    {
        var registry = new PathCaseRegistry();

        Assert.Equal(@"Data\textures\a.dds", registry.Canonicalize(@"Data\textures\a.dds"));
        Assert.Equal(@"Data\textures\b.dds", registry.Canonicalize(@"data\TEXTURES\b.dds"));
    }

    /// <summary>
    /// Segments settle independently, and a segment is only ever compared against siblings of the
    /// same parent — <c>a\clutter</c> saying "clutter" must not rename <c>b\Clutter</c>.
    /// </summary>
    [Fact]
    public void ASegmentIsResolvedAgainstItsOwnParentOnly()
    {
        var registry = new PathCaseRegistry();

        registry.Canonicalize(@"meshes\clutter\x.nif");

        Assert.Equal(@"textures\Clutter\y.dds", registry.Canonicalize(@"textures\Clutter\y.dds"));
        Assert.Equal(@"meshes\clutter\z.nif",   registry.Canonicalize(@"meshes\CLUTTER\z.nif"));
    }

    /// <summary>
    /// File names are left exactly as written. They are not containers, so nothing nests inside them,
    /// and the conflict map already collapses them case-insensitively.
    /// </summary>
    [Fact]
    public void TheFileNameIsNeverRewritten()
    {
        var registry = new PathCaseRegistry();

        registry.Canonicalize(@"Data\readme.txt");

        Assert.Equal(@"Data\README.TXT", registry.Canonicalize(@"data\README.TXT"));
        Assert.Equal("loose.esp", registry.Canonicalize("loose.esp"));
    }
}
