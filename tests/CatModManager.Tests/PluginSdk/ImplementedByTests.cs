using System.Linq;
using System.Reflection;
using CatModManager.Capabilities;
using CatModManager.PluginSdk;
using CatModManager.Theme;

namespace CatModManager.Tests.PluginSdk;

public class ImplementedByTests
{
    [Fact]
    public void EveryPublicInterfaceOfTheSdkSaysWhoImplementsIt()
    {
        var unmarked = new[] { typeof(ICmmPlugin).Assembly, typeof(CmmHandler).Assembly, typeof(ListReorder).Assembly }
            .SelectMany(a => a.GetExportedTypes())
            .Where(t => t.IsInterface && t.GetCustomAttribute<ImplementedByAttribute>() == null)
            .Select(t => t.FullName);

        Assert.Empty(unmarked);
    }
}
