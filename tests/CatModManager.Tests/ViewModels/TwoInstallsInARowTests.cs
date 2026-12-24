using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.ViewModels;

[Integration]
public sealed class TwoInstallsInARowTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-two-" + Path.GetRandomFileName());
    private readonly AppSessionState _session = new();
    private readonly ModLibrary _library = new();
    private readonly List<PendingInstall> _asked = [];
    private readonly List<(string Archive, string Name, string? Updated)> _installed = [];
    private readonly RecordingInstaller _recorder = new();
    private readonly ModInstallationCoordinator _coordinator;
    private readonly IModManagerState _state;

    public TwoInstallsInARowTests()
    {
        Directory.CreateDirectory(_root);

        var management = Substitute.For<IModManagementService>();
        management.InstallModFromMappingAsync(default!, default!, default!, default!, default, default, default)
            .ReturnsForAnyArgs(call =>
            {
                _installed.Add((Path.GetFileName(call.ArgAt<string>(0)), call.ArgAt<string>(1), call.ArgAt<string?>(4)));
                return Task.FromResult(call.ArgAt<string?>(4) ?? Path.Combine(_root, call.ArgAt<string>(1)));
            });

        var host = new UiExtensionHost();
        host.RegisterModInstaller(_recorder);
        var config = new GameConfigViewModel(Substitute.For<IGameSupportService>(),
            Substitute.For<CatModManager.Core.Services.GameDiscovery.IGameDiscoveryService>(), new MockLogService())
        {
            ModsFolderPath = _root,
        };

        _coordinator = new ModInstallationCoordinator(management, Substitute.For<IModScanner>(),
            Substitute.For<IArchiveExtractor>(), new PhysicalFileService(), new MockLogService(),
            _session, host, () => config, () => _library, (_, _) => { });

        _session.RequestInstallModAction = _asked.Add;
        _state = new ModManagerStateAdapter(_session);
    }

    [AvaloniaFact]
    public async Task EachRequestKeepsItsChoicesNameAndFolder()
    {
        var existing = new Mod("Old", "/old.zip", 1) { ModRootPath = Path.Combine(_root, "Old") };
        _library.InsertNewMod(existing);
        var first = new FomodPreset();
        var second = new FomodPreset();

        _state.RequestInstallMod(new InstallRequest(Archive("a")) { Name = "First", FomodPreset = first, Version = "2.0" });
        _state.RequestInstallMod(new InstallRequest(Archive("b"))
        {
            Name = "Second", FomodPreset = second, FolderToUpdate = existing.ModRootPath, Group = "Armour",
        });
        foreach (var order in _asked) await _coordinator.InstallAsync(order);

        Assert.Equal([first, second], _recorder.Presets);
        Assert.Equal([("a.zip", "First", null), ("b.zip", "Second", existing.ModRootPath)], _installed);
        Assert.Equal("2.0", _library.AllMods.Single(m => m.Name == "First").Version);
        Assert.Equal("Armour", existing.Group);
    }

    [AvaloniaFact]
    public async Task TheOlderCallsDoNotMixTheirChoicesEither()
    {
        var existing = new Mod("Old", "/old.zip", 1) { ModRootPath = Path.Combine(_root, "Old") };
        _library.InsertNewMod(existing);
        var first = new FomodPreset();
        var second = new FomodPreset();

        _state.SetInstallFolderHint(existing.ModRootPath);
        _state.RequestInstallMod(Archive("a"), first);
        _state.SetInstallFolderHint(null);
        _state.RequestInstallMod(Archive("b"), second);
        foreach (var order in _asked) await _coordinator.InstallAsync(order);

        Assert.Equal([first, second], _recorder.Presets);
        Assert.Equal([existing.ModRootPath, null], _installed.Select(i => i.Updated));
    }

    [AvaloniaFact]
    public async Task AnArchiveTheListKnowsGetsItsNameVersionAndGroupWhenInstalledByHand()
    {
        _session.DescribeDownload = path => new InstallRequest(path) { Name = "Known", Version = "3.1", Group = "Armour" };

        await _coordinator.InstallModAtMountPointAsync(Archive("c"), null);

        var mod = Assert.Single(_library.AllMods);
        Assert.Equal(("Known", "3.1", "Armour"), (mod.Name, mod.Version, mod.Group));
    }

    private string Archive(string name) => TestArchive.At(Path.Combine(_root, name + ".zip"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class RecordingInstaller : IModInstaller
    {
        public List<FomodPreset?> Presets { get; } = [];

        public bool CanInstall(string archivePath) => true;

        public Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx)
        {
            Presets.Add(ctx.FomodPreset);
            return Task.FromResult(InstallResult.Success(new FileMapping([])));
        }
    }
}
