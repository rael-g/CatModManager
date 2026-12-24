using CatModManager.Core.Services.Downloads;
using Xunit;

namespace CatModManager.Tests.Core.Downloads;

public class LinkTextTests
{
    [Theory]
    [InlineData("any://file", true)]
    [InlineData("web+mod://file?key=1", true)]
    [InlineData("C://games", false)]
    [InlineData("--verbose", false)]
    [InlineData("/home/user/mod.zip", false)]
    public void OnlyASchemeMakesALink(string argument, bool link) =>
        Assert.Equal(link, LinkText.IsLink(argument));

    [Fact]
    public void ALogKeepsOnlyTheScheme() =>
        Assert.Equal("any://...", LinkText.Redacted("any://file?key=secret"));
}
