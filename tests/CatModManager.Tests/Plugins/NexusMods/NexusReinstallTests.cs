using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.NexusMods;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

[Integration]
public sealed class NexusReinstallTests : IDisposable
{
    private static readonly ModOrigin Sword = new("nexus", "skyrimspecialedition/mods/100/files/200");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_NexusRe_" + Guid.NewGuid().ToString("N"));
    private readonly FakeModOrigins _origins = new();
    private readonly IModManagerState _state = Substitute.For<IModManagerState>();
    private readonly NexusReinstallAction _action;

    public NexusReinstallTests()
    {
        Directory.CreateDirectory(_dir);
        _state.DownloadsFolderPath.Returns(_dir);
        _action = new NexusReinstallAction(new NexusInstalled(_origins), new FakeDownloads(), _state, new SilentLogger());
    }

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public async Task TheModIsInstalledAgainFromItsPackageInTheDownloadsFolder()
    {
        var mod = new Mod("Sword", Path.Combine(_dir, "Sword"), 0);
        _origins.Add(mod.ModRootPath, Sword, package: "sword.7z");
        Assert.False(_action.IsVisible([mod]));
        var package = Path.Combine(_dir, "sword.7z");
        File.WriteAllText(package, "sword");

        Assert.True(_action.IsVisible([mod]));
        await _action.ExecuteAsync([mod]);

        _state.Received(1).RequestInstallMod(Arg.Is<InstallRequest>(r =>
            r.Path == package && r.FolderToUpdate == mod.ModRootPath && r.Origin == Sword));
    }
}
