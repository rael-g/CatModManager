using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.PluginSdk;

public class FileSizeTests
{
    [Theory]
    [InlineData(0L,          0,   "B")]
    [InlineData(1023L,       1023, "B")]
    [InlineData(1024L,       1,   "KB")]
    [InlineData(1536L,       1.5, "KB")]
    [InlineData(5L << 30,    5,   "GB")]
    [InlineData(2048L << 40, 2048, "TB")]
    public void ItReadsInTheLargestUnitThatFits(long bytes, double number, string unit) =>
        Assert.Equal($"{number:0.#} {unit}", FileSize.Text(bytes));
}
