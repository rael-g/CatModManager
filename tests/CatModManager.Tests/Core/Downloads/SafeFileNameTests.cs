using System.IO;
using System.Text;
using CatModManager.Core.Services.Downloads;
using Xunit;

namespace CatModManager.Tests.Core.Downloads;

public class SafeFileNameTests
{
    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("..\\..\\windows\\system.ini", "system.ini")]
    [InlineData("C:evil.zip", "C_evil.zip")]
    [InlineData("..", "download")]
    [InlineData("", "download")]
    [InlineData("a/b/", "download")]
    [InlineData(".hidden", "hidden")]
    [InlineData("con.zip", "_con.zip")]
    [InlineData("what?\n.zip. ", "what__.zip")]
    public void AHostileNameBecomesAPlainFileName(string given, string expected) =>
        Assert.Equal(expected, SafeFileName.From(given));

    [Fact]
    public void ALongNameKeepsItsExtension()
    {
        var name = SafeFileName.From(new string('é', 500) + ".7z");

        Assert.EndsWith(".7z", name);
        Assert.True(Encoding.UTF8.GetByteCount(name) <= 200);
    }

    [Fact]
    public void ANumberGoesBeforeTheExtension() =>
        Assert.Equal("mod (2).zip", SafeFileName.Numbered("mod.zip", 2));
}
