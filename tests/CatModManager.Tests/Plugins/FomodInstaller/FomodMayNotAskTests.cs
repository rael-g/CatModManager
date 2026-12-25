using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.FomodInstaller;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Plugins.FomodInstaller;

[Integration]
public sealed class FomodMayNotAskTests : IDisposable
{
    private readonly string _mod = Path.Combine(Path.GetTempPath(), "cmm-fomod-" + Path.GetRandomFileName());

    public FomodMayNotAskTests()
    {
        Directory.CreateDirectory(Path.Combine(_mod, "fomod"));
        File.WriteAllText(Path.Combine(_mod, "fomod", "ModuleConfig.xml"),
            "<config><moduleName>Asks</moduleName></config>");
    }

    public void Dispose() => Directory.Delete(_mod, true);

    [Fact]
    public async Task WithSomethingToAskAndNotAllowedToItSaysSo()
    {
        var installer = new FomodModInstaller(Substitute.For<IPluginLogger>(), new FolderArchiveExtractor());
        var context = Substitute.For<IInstallContext>();
        context.MayAsk.Returns(false);
        context.Choices.Returns((string?)null);

        var result = await installer.InstallAsync(_mod, context);

        Assert.Equal((true, false, true), (installer.HeedsMayAsk, result.IsSuccess, result.MustAsk));
    }
}
