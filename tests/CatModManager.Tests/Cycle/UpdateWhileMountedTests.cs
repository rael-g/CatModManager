using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// Unmounting reports the files the game wrote to, and not those the application rewrote or deleted
/// by updating a mod or joining a package to it.
/// </summary>
[Integration]
public sealed class UpdateWhileMountedTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-mounted-" + Path.GetRandomFileName());
    private readonly List<string> _lines = [];

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaTheory]
    [InlineData(SameNameAnswer.Update)]
    [InlineData(SameNameAnswer.Join)]
    public async Task OnlyWhatTheGameWroteIsReported(SameNameAnswer answer)
    {
        var (rig, app) = await StartMountedAsync();
        FileClock.PastEverythingIn(rig.Data);
        File.WriteAllText(Path.Combine(rig.Data, "played.esp"), "written by the game");
        var mod = app.Library.AllMods.Single();

        app.Installer.AskSameName = _ => Task.FromResult(answer);
        await app.Installer.InstallAsync(new InstallRequest(Package(2, "rewritten.esp")) { Name = mod.Name });
        Assert.Null(mod.InstallError);
        Assert.True((await app.Vfs.UnmountAsync()).IsSuccess);

        var reported = _lines.Where(line => line.Contains("was written to while it was deployed")).ToList();
        Assert.Contains("'played.esp'", Assert.Single(reported));
    }

    [AvaloniaFact]
    public async Task RemovingAModReportsNothingOfIt()
    {
        var (_, app) = await StartMountedAsync();

        Assert.True(await app.RemoveModsAsync([app.Library.AllMods.Single()]));
        Assert.True((await app.Vfs.UnmountAsync()).IsSuccess);

        Assert.DoesNotContain(_lines, line => line.Contains("was written to while it was deployed"));
    }

    /// <summary>A mod of three files, deployed.</summary>
    private async Task<(CycleRig, MainWindowViewModel)> StartMountedAsync()
    {
        var rig = new CycleRig(_root);
        rig.Log.OnLog += entry => _lines.Add(entry.Text);
        await rig.CreateGameAsync();
        var database = new AppDatabase(new TempPathService(rig.AppData));
        var deployed = new DeployedFiles(new SqliteHardlinkStateStore(database), new MockLogService());
        var app = await App.StartAsync(rig, management: new ModManagementService(
            new PhysicalFileService(), rig.Log, new LibArchiveExtractor(), deployed));
        app.Installer.InstallData =
            new InstallDataRecorder(new SqliteInstallDataStore(database), new PackageHasher(database));
        app.Installer.Deployed = deployed;

        await app.Installer.InstallAsync(new InstallRequest(Package(1, "rewritten.esp", "dropped.esp", "played.esp")));
        app.Library.AllMods.Single().IsEnabled = true;
        await app.ProfileManager.FinishSavesAsync();
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);

        return (rig, app);
    }

    private string Package(int version, params string[] entries)
    {
        var folder = Path.Combine(_root, "packages", version.ToString());
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Mod.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write($"{entry} of version {version}");
        }
        return path;
    }
}
