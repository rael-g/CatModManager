using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>A first install that failed has no folder, so nothing about it is kept past the session.</summary>
[Integration]
public sealed class FailedFirstInstallTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Failed_" + Guid.NewGuid().ToString("N"));
    private readonly CycleRig _rig;

    public FailedFirstInstallTests() => _rig = new CycleRig(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string Package => Path.Combine(_root, "sources", "Smoke.zip");

    [AvaloniaFact]
    public async Task ItsRowStaysOnScreenAndIsNotSaved()
    {
        var app = await StartWithAFailedInstallAsync();

        await app.RefreshCommand.ExecuteAsync(null);
        await app.ProfileManager.SaveProfile();

        var row = Assert.Single(app.Library.AllMods);
        Assert.NotNull(row.InstallError);
        var profile = app.ProfileManager.CurrentProfile!.Id;
        Assert.Empty((await _rig.Profiles.LoadProfileAsync(profile))!.Mods);
    }

    [AvaloniaFact]
    public async Task TryingAgainReplacesItsRow()
    {
        var app = await StartWithAFailedInstallAsync();
        await app.Installer.InstallModAtMountPointAsync(Package, null);

        var row = Assert.Single(app.Library.AllMods);
        Assert.Null(row.InstallError);
        Assert.True(File.Exists(Path.Combine(row.ModRootPath, "smoke.esp")));
    }

    private async Task<MainWindowViewModel> StartWithAFailedInstallAsync()
    {
        await _rig.CreateGameAsync();
        CycleRig.Write(Path.Combine(_root, "packed", "smoke.esp"), "smoke");
        Directory.CreateDirectory(Path.GetDirectoryName(Package)!);
        ZipFile.CreateFromDirectory(Path.Combine(_root, "packed"), Package);
        var app = await App.StartAsync(_rig, management: new FailsOnce(new ModManagementService(
            new PhysicalFileService(), _rig.Log, new LibArchiveExtractor())));

        await app.Installer.InstallModAtMountPointAsync(Package, null);

        Assert.NotNull(Assert.Single(app.Library.AllMods).InstallError);
        return app;
    }

    /// <summary>The first copy fails, as with a full disk.</summary>
    private sealed class FailsOnce(IModManagementService inner) : IModManagementService
    {
        private bool _failed;

        public Task<string> InstallModFromMappingAsync(
            string archivePath, string modName, string targetBaseDir, FileMapping fileMapping,
            string? overrideTargetPath = null, IProgress<double>? progress = null, CancellationToken ct = default,
            ICollection<FileMove>? copied = null, bool keepSpelling = false)
        {
            if (!_failed)
            {
                _failed = true;
                throw new IOException("No space left on device.");
            }

            return inner.InstallModFromMappingAsync(
                archivePath, modName, targetBaseDir, fileMapping, overrideTargetPath, progress, ct, copied, keepSpelling);
        }
    }
}
