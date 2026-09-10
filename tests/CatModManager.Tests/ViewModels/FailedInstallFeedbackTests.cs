using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.Tests.Support;
using CatModManager.PluginSdk;
using Avalonia.Headless.XUnit;
using Xunit;

namespace CatModManager.Tests.ViewModels;

/// <summary>
/// A failing install was indistinguishable from a cancelled one: both ended with an empty path, so
/// the row was dropped and the status said "cancelled". The mod appeared and vanished, and the only
/// trace was a line in the log.
/// </summary>
public class FailedInstallFeedbackTests
{
    // AvaloniaFact, not Fact: the install path marshals list updates through Dispatcher.UIThread.
    [AvaloniaFact]
    public async Task AFailedInstallLeavesTheRowInTheListCarryingTheReason()
    {
        var (installer, modList) = Build(new ThrowingModManagement("Could not load file or assembly 'SharpCompress'"));

        await installer.InstallModAtMountPointAsync(ArchivePath, null);

        var mod = Assert.Single(modList.AllMods);
        Assert.True(mod.HasInstallError);
        Assert.Contains("SharpCompress", mod.InstallError);
        Assert.False(mod.IsInstalling);
    }

    [AvaloniaFact]
    public async Task AFailedInstallSaysSoInTheStatusMessage()
    {
        var (installer, _) = Build(new ThrowingModManagement("boom"));

        await installer.InstallModAtMountPointAsync(ArchivePath, null);

        Assert.Contains("failed", installer.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("boom", installer.StatusMessage);
        Assert.DoesNotContain("cancel", installer.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A mod that failed to install has no files, so it must not be handed to a mount.</summary>
    [AvaloniaFact]
    public async Task AFailedModIsNotUsable()
    {
        var (installer, modList) = Build(new ThrowingModManagement("boom"));

        await installer.InstallModAtMountPointAsync(ArchivePath, null);

        var mod = Assert.Single(modList.AllMods);
        Assert.True(mod.IsEnabled);
        Assert.False(mod.IsUsable);
    }

    /// <summary>Cancelling is the one case where dropping the row is right — the user asked for it.</summary>
    [AvaloniaFact]
    public async Task ACancelledInstallStillDropsTheRow()
    {
        var (installer, modList) = Build(new CancellingModManagement());

        await installer.InstallModAtMountPointAsync(ArchivePath, null);

        Assert.Empty(modList.AllMods);
        Assert.Contains("cancel", installer.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task RetryingClearsTheFailureMark()
    {
        string installed = Path.Combine(Path.GetTempPath(), "cmm-retry-" + Path.GetRandomFileName());
        Directory.CreateDirectory(installed);
        try
        {
            var management = new SwitchableModManagement(installed);
            var (installer, modList) = Build(management);

            await installer.InstallModAtMountPointAsync(ArchivePath, null);
            Assert.True(Assert.Single(modList.AllMods).HasInstallError);

            management.Succeed = true;
            await installer.InstallModAtMountPointAsync(ArchivePath, null);

            var mod = Assert.Single(modList.AllMods);
            Assert.False(mod.HasInstallError);
            Assert.True(mod.IsUsable);
        }
        finally
        {
            if (Directory.Exists(installed)) Directory.Delete(installed, recursive: true);
        }
    }

    private static string ArchivePath => Path.Combine(Path.GetTempPath(), "MyMod.zip");

    private static (ModInstallationCoordinator, ModListViewModel) Build(IModManagementService management)
    {
        var gameConfig = new GameConfigViewModel(new StubGameSupports(), new StubDiscovery(), new MockLogService())
        {
            ModsFolderPath = Path.GetTempPath()
        };
        var modList = new ModListViewModel();

        var installer = new ModInstallationCoordinator(
            management,
            new StubScanner(),
            new LibArchiveExtractor(),
            new PhysicalFileService(),
            new MockLogService(),
            new AppSessionState(),
            uiExtensionHost: null,
            () => gameConfig,
            () => modList,
            (_, _) => { });

        return (installer, modList);
    }

    private sealed class ThrowingModManagement(string message) : IModManagementService
    {
        public Task<string> InstallModAsync(string s, string t, string? o = null, IProgress<double>? p = null, CancellationToken ct = default)
            => Task.FromException<string>(new FileNotFoundException(message));
        public Task<string> InstallModFromMappingAsync(string a, string n, string t, Dictionary<string, string> m, string? o = null, IProgress<double>? p = null, CancellationToken ct = default)
            => InstallModAsync(a, t, o, p, ct);
        public Task<string> InstallModToRootAsync(string a, string n, string t, IProgress<double>? p = null, CancellationToken ct = default)
            => InstallModAsync(a, t, null, p, ct);
    }

    /// <summary>Returns the empty path the real service returns when the token is tripped.</summary>
    private sealed class CancellingModManagement : IModManagementService
    {
        public Task<string> InstallModAsync(string s, string t, string? o = null, IProgress<double>? p = null, CancellationToken ct = default)
            => Task.FromResult(string.Empty);
        public Task<string> InstallModFromMappingAsync(string a, string n, string t, Dictionary<string, string> m, string? o = null, IProgress<double>? p = null, CancellationToken ct = default)
            => Task.FromResult(string.Empty);
        public Task<string> InstallModToRootAsync(string a, string n, string t, IProgress<double>? p = null, CancellationToken ct = default)
            => Task.FromResult(string.Empty);
    }

    private sealed class SwitchableModManagement(string installed) : IModManagementService
    {
        public bool Succeed { get; set; }

        public Task<string> InstallModAsync(string s, string t, string? o = null, IProgress<double>? p = null, CancellationToken ct = default)
            => Succeed ? Task.FromResult(installed) : Task.FromException<string>(new IOException("boom"));
        public Task<string> InstallModFromMappingAsync(string a, string n, string t, Dictionary<string, string> m, string? o = null, IProgress<double>? p = null, CancellationToken ct = default)
            => InstallModAsync(a, t, o, p, ct);
        public Task<string> InstallModToRootAsync(string a, string n, string t, IProgress<double>? p = null, CancellationToken ct = default)
            => InstallModAsync(a, t, null, p, ct);
    }

    private sealed class StubScanner : IModScanner
    {
        public Task<IEnumerable<Mod>> ScanDirectoryAsync(string p) => Task.FromResult<IEnumerable<Mod>>([]);
    }

    private sealed class StubGameSupports : IGameSupportService
    {
        public IGameSupport Default => new GenericGameSupport();
        public void RefreshSupports() { }
        public IEnumerable<IGameSupport> GetAllSupports() => [Default];
        public IGameSupport GetSupportById(string? id) => Default;
        public IGameSupport DetectSupport(string? path) => Default;
    }

    private sealed class StubDiscovery : CatModManager.Core.Services.GameDiscovery.IGameDiscoveryService
    {
        public Task<IReadOnlyList<CatModManager.Core.Services.GameDiscovery.GameInstallation>> ScanAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CatModManager.Core.Services.GameDiscovery.GameInstallation>>([]);
    }
}
