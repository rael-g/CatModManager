using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>
/// A profile whose name NTFS refuses: every way of arriving at its capture folder has to arrive at
/// the same one, spelled so the library takes it, or at the one an earlier version created.
/// </summary>
[Integration]
public sealed class PortableCaptureTests : IDisposable
{
    private const string Named = "GTA IV: TCE";
    private const string Portable = "[overwrite] GTA IV_ TCE \u2014 data";
    private const string Added = "added.log";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Portable_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACaptureIsListedUnderThePortableName(bool anotherProfileIsOpenByThen)
    {
        var (rig, profile, other) = await AGameAsync();
        var app = await App.StartAsync(rig);
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");

        if (anotherProfileIsOpenByThen)
        {
            Assert.True(await app.ProfileManager.SwitchToAsync(other));
            Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        }
        else await app.Shutdown();

        var folder = Path.Combine(rig.Mods, Portable);
        Assert.Equal("added by the game", File.ReadAllText(Path.Combine(folder, Added)));
        Assert.Equal([folder], await CaptureFoldersOfAsync(rig, profile));
    }

    [AvaloniaFact]
    public async Task AFolderFromAnEarlierVersionIsStillTheProfilesOwn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows never allowed the old name.");
        var (rig, profile, _) = await AGameAsync();
        var legacy = Path.Combine(rig.Mods, $"[overwrite] {Named} \u2014 data");
        CycleRig.Write(Path.Combine(legacy, "earlier.log"), "captured earlier");
        await rig.Overwrites.RegisterAsync(CycleRig.GameId, legacy, CycleRig.MountPointId);
        await rig.Profiles.AddCaptureFolderAsync(profile, legacy, CycleRig.MountPointId);

        var app = await App.StartAsync(rig);
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        Assert.Equal("captured earlier", File.ReadAllText(Path.Combine(rig.Data, "earlier.log")));
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");
        await app.Shutdown();

        Assert.Equal("added by the game", File.ReadAllText(Path.Combine(legacy, Added)));
        Assert.False(Directory.Exists(Path.Combine(rig.Mods, Portable)));
        Assert.Equal([legacy], await CaptureFoldersOfAsync(rig, profile));
    }

    [AvaloniaFact]
    public async Task ACopyOfTheProfileGetsAPortableFolderOfItsOwn()
    {
        var (rig, _, _) = await AGameAsync();
        var app = await App.StartAsync(rig);
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");
        Assert.True((await app.Vfs.UnmountAsync()).IsSuccess);

        await app.ProfileManager.DuplicateProfile();

        var copy = app.ProfileManager.CurrentProfile!;
        var folder = Path.Combine(rig.Mods, "[overwrite] GTA IV_ TCE copy \u2014 data");
        Assert.Equal("added by the game", File.ReadAllText(Path.Combine(folder, Added)));
        Assert.Equal([folder], await CaptureFoldersOfAsync(rig, copy.Id));
    }

    private static async Task<string[]> CaptureFoldersOfAsync(CycleRig rig, long profile) =>
        (await rig.Profiles.LoadProfileAsync(profile))!.Mods
            .Select(m => m.ModRootPath)
            .Where(path => Path.GetFileName(path).StartsWith("[overwrite]", StringComparison.Ordinal))
            .ToArray();

    private async Task<(CycleRig Rig, long Profile, long Other)> AGameAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        var mod = Path.Combine(rig.Mods, CycleRig.FolderModName);
        CycleRig.Write(Path.Combine(mod, "overhaul.esp"), "overhaul");
        var profile = Assert.Single(await rig.Profiles.ListProfilesAsync(CycleRig.GameId));
        await rig.Profiles.SaveProfileAsync(new Profile
        {
            Id = profile.Id,
            Name = Named,
            GameId = CycleRig.GameId,
            Mods = [new Mod(CycleRig.FolderModName, mod, 0) { IsEnabled = true }],
        });
        await rig.Profiles.RenameProfileAsync(profile.Id, Named);
        var other = await rig.Profiles.SaveProfileAsync(new Profile { Name = "Other", GameId = CycleRig.GameId });
        await rig.Decisions.RememberAsync(CycleRig.GameId, Added, FileDisposition.Capture);
        return (rig, profile.Id, other);
    }
}
