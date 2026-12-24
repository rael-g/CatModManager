using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.ViewModels;

/// <summary>Closing while a package that becomes several mods is being installed.</summary>
[Integration]
public sealed class ClosingAPackageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-parts-" + Path.GetRandomFileName());
    private readonly ModLibrary _library = new();
    private readonly List<(string Name, TaskCompletionSource<string> Finish)> _parts = [];
    private readonly ModInstallationCoordinator _coordinator;
    private bool _holdEveryPart;

    public ClosingAPackageTests()
    {
        Directory.CreateDirectory(_root);

        var management = Substitute.For<IModManagementService>();
        management.InstallModFromMappingAsync(default!, default!, default!, default!, default, default, default)
            .ReturnsForAnyArgs(call =>
            {
                var finish = new TaskCompletionSource<string>();
                _parts.Add((call.ArgAt<string>(1), finish));
                if (_parts.Count > 1 && !_holdEveryPart) finish.SetResult(Path.Combine(_root, call.ArgAt<string>(1)));
                return finish.Task;
            });

        var installer = Substitute.For<IModInstaller>();
        installer.Name.Returns("two");
        installer.CanInstall(default!).ReturnsForAnyArgs(true);
        installer.InstallAsync(default!, default!).ReturnsForAnyArgs(InstallResult.Success(
            [new InstalledPart("Main", new FileMapping()), new InstalledPart("Extra", new FileMapping())]));

        var host = new UiExtensionHost();
        host.RegisterModInstaller(installer);
        var config = new GameConfigViewModel(Substitute.For<IGameSupportService>(),
            Substitute.For<CatModManager.Core.Services.GameDiscovery.IGameDiscoveryService>(), new MockLogService())
        {
            ModsFolderPath = _root,
        };

        _coordinator = new ModInstallationCoordinator(management, Substitute.For<IModScanner>(),
            Substitute.For<IArchiveExtractor>(), new PhysicalFileService(), new MockLogService(),
            new AppSessionState(), host, () => config, () => _library, (_, _) => { });
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task TheWaitLastsUntilTheLastPartIsIn()
    {
        _holdEveryPart = true;
        var installing = Install();
        await UntilAsync(() => _parts.Count == 1);
        var waiting = _coordinator.WaitForTasks();

        Finish(0);
        await UntilAsync(() => _parts.Count == 2);
        Assert.False(waiting.IsCompleted);

        Finish(1);
        await waiting;
        await installing;
    }

    [AvaloniaFact]
    public async Task NoPartStartsAfterEverythingIsCancelled()
    {
        var installing = Install();
        await UntilAsync(() => _parts.Count == 1);

        _coordinator.CancelAll();
        var waiting = _coordinator.WaitForTasks();
        Finish(0);
        await waiting;
        await installing;

        Assert.Equal(["Main"], _parts.Select(p => p.Name));
        Assert.Equal(["Main"], _library.AllMods.Select(m => m.Name));
    }

    private Task Install() => _coordinator.InstallModAtMountPointAsync(
        TestArchive.At(Path.Combine(_root, "package.zip")), null);

    private void Finish(int part) => _parts[part].Finish.SetResult(Path.Combine(_root, _parts[part].Name));

    private static async Task UntilAsync(Func<bool> done)
    {
        while (!done()) await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
}
