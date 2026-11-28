using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.PluginSdk;

public class PortableFileNameTests
{
    [Theory]
    [InlineData("Grand Theft Auto IV: The Complete Edition", "Grand Theft Auto IV_ The Complete Edition")]
    [InlineData("a*b?c\"d<e>f|g", "a_b_c_d_e_f_g")]
    [InlineData("a/b\\c", "a_b_c")]
    [InlineData("ends with dots...", "ends with dots")]
    [InlineData("ends with space ", "ends with space")]
    public void ANameNtfsWouldRefuseComesOutOneItTakes(string name, string expected)
        => Assert.Equal(expected, PortableFileName.Clean(name));
}
