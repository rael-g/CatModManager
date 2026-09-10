using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.Tests.Support;
using Avalonia.Headless.XUnit;
using Xunit;

namespace CatModManager.Tests.ViewModels;

/// <summary>
/// A post-install stage rewrites the mapping an install is about to apply, and reaches the archives
/// no installer claimed — which is the whole point, since the mod that ships wrapped in a folder of
/// its own name usually carries no FOMOD either.
/// </summary>
public class PostInstallStageTests
{
    [AvaloniaFact]
    public async Task AStageCanUnwrapAnArchiveThatNoInstallerClaimed()
    {
        await using var world = new InstallWorld();
        world.Host.RegisterPostInstallStage(new UnwrapSingleTopLevelFolder());

        await world.InstallAsync();

        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "WrappedMod", "Data", "thing.esp")));
        Assert.False(Directory.Exists(Path.Combine(world.ModsFolder, "WrappedMod", "WrappedMod")));
    }

    [AvaloniaFact]
    public async Task WithNoStageRegisteredTheArchiveInstallsVerbatim()
    {
        await using var world = new InstallWorld();

        await world.InstallAsync();

        Assert.True(File.Exists(Path.Combine(world.ModsFolder, "WrappedMod", "WrappedMod", "Data", "thing.esp")));
    }

    private sealed class UnwrapSingleTopLevelFolder : IPostInstallStage
    {
        public Task<Dictionary<string, string>> TransformAsync(
            string archivePath, IReadOnlyDictionary<string, string> fileMapping, IInstallContext ctx)
        {
            if (fileMapping.Count != 1)
                return Task.FromResult(fileMapping.ToDictionary(e => e.Key, e => e.Value));

            var only = fileMapping.Single();
            return Task.FromResult(new Dictionary<string, string> { [only.Key] = string.Empty });
        }
    }

    private sealed class InstallWorld : IAsyncDisposable
    {
        public string ModsFolder { get; }
        public UiExtensionHost Host { get; } = new();

        private readonly string _archivePath;
        private readonly ModInstallationCoordinator _installer;

        public InstallWorld()
        {
            ModsFolder = Path.Combine(Path.GetTempPath(), "cmm-stage-" + Path.GetRandomFileName());
            Directory.CreateDirectory(ModsFolder);

            string staging = Path.Combine(ModsFolder, "staging", "WrappedMod", "Data");
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging, "thing.esp"), "esp");

            _archivePath = Path.Combine(ModsFolder, "WrappedMod.zip");
            ZipFile.CreateFromDirectory(Path.Combine(ModsFolder, "staging"), _archivePath);
            Directory.Delete(Path.Combine(ModsFolder, "staging"), true);

            var log = new MockLogService();
            var files = new PhysicalFileService();
            var extractor = new LibArchiveExtractor();

            var gameConfig = new GameConfigViewModel(new StubSupports(), new StubDiscovery(), log)
            {
                ModsFolderPath = ModsFolder
            };

            _installer = new ModInstallationCoordinator(
                new ModManagementService(files, log, extractor),
                new StubScanner(),
                extractor,
                files,
                log,
                new AppSessionState(),
                Host,
                () => gameConfig,
                () => new ModListViewModel(),
                (_, _) => { });
        }

        public Task InstallAsync() => _installer.InstallModAtMountPointAsync(_archivePath, null);

        public ValueTask DisposeAsync()
        {
            try { Directory.Delete(ModsFolder, true); } catch { }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubScanner : IModScanner
    {
        public Task<IEnumerable<Mod>> ScanDirectoryAsync(string p) => Task.FromResult<IEnumerable<Mod>>([]);
    }

    private sealed class StubSupports : IGameSupportService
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
