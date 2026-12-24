using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>Captures and mounts belong to a profile by its id, not by what it is called.</summary>
[Integration]
public sealed class OwnerByIdTests : IDisposable
{
    private const string Added = "added.log";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_ById_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task AMountStaysItsProfilesWhenItIsRenamedAndAnotherTakesTheName()
    {
        var rig = await AGameAsync();
        var first = await AProfileAsync(rig, CycleRig.GameId, "Hard");
        var app = await App.StartAsync(rig);
        await app.ProfileManager.RefreshListAsync(app.ProfileManager.CurrentProfile?.Id);
        Assert.True(await app.ProfileManager.SwitchToAsync(first));
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");

        await rig.Profiles.RenameProfileAsync(first, "Harder");
        var newcomer = await AProfileAsync(rig, CycleRig.GameId, "Hard");
        await app.ProfileManager.RefreshListAsync(first);
        Assert.True(await app.ProfileManager.SwitchToAsync(newcomer));

        Assert.False(app.Vfs.IsVfsMounted);
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        Assert.Single(await CapturesOfAsync(rig, first));
        Assert.Empty(await CapturesOfAsync(rig, newcomer));
    }

    [Fact]
    public async Task TwoGamesSharingAModsFolderKeepProfilesOfOneNameApart()
    {
        var rig = await AGameAsync();
        var otherGame = await rig.CreateOtherGameAsync();
        var mine = Assert.Single(await rig.Profiles.ListProfilesAsync(CycleRig.GameId)).Id;
        var theirs = await AProfileAsync(rig, otherGame, CycleRig.Profile);
        await rig.Decisions.RememberAsync(otherGame, Added, FileDisposition.Capture);

        await PlayAsync(rig, CycleRig.GameId, rig.GamePath);
        await PlayAsync(rig, otherGame, Path.Combine(_root, "other game"));

        var ofMine = Assert.Single(await CapturesOfAsync(rig, mine));
        var ofTheirs = Assert.Single(await CapturesOfAsync(rig, theirs));
        Assert.NotEqual(ofMine, ofTheirs, StringComparer.OrdinalIgnoreCase);
        Assert.Single(Directory.GetFiles(ofMine));
        Assert.Single(Directory.GetFiles(ofTheirs));
    }

    [Theory]
    [InlineData("[overwrite] Default \u2014 data", false, true)]
    [InlineData("[overwrite] default \u2014 data", false, false)]
    [InlineData("[overwrite] Default \u2014 data", true, false)]
    public async Task AFolderAlreadyOnDiskIsTakenOnlyWhenNobodyHasItAndItIsSpelledExactly(
        string onDisk, bool listedByAnother, bool reused)
    {
        var rig = await AGameAsync();
        var folder = Path.Combine(rig.Mods, onDisk);
        CycleRig.Write(Path.Combine(folder, "old.log"), "old");
        if (listedByAnother)
        {
            var other = await AProfileAsync(rig, CycleRig.GameId, "Other");
            await rig.Overwrites.RegisterAsync(CycleRig.GameId, folder, CycleRig.MountPointId);
            await rig.Profiles.AddCaptureFolderAsync(other, folder, CycleRig.MountPointId);
        }

        var chosen = await rig.Vfs.CaptureFolderForAsync(
            rig.Mods, new(CycleRig.GameId, CycleRig.Profile), CycleRig.MountPointId);

        Assert.Equal(reused, chosen == folder);
        if (!reused) Assert.False(Directory.Exists(chosen));
    }

    private static async Task<string[]> CapturesOfAsync(CycleRig rig, long profile) =>
        (await rig.Profiles.LoadProfileAsync(profile))!.Mods
            .Select(m => m.ModRootPath)
            .Where(path => Path.GetFileName(path).StartsWith("[overwrite]", StringComparison.Ordinal))
            .ToArray();

    private static async Task PlayAsync(CycleRig rig, long gameId, string gameFolder)
    {
        var mounted = await rig.Vfs.MountAsync(new MountOptions
        {
            GameFolderPath = gameFolder,
            OverwriteFolderPath = rig.Mods,
            ActiveMods = [new Mod("mod", Path.Combine(rig.Mods, CycleRig.FolderModName), 0) { IsEnabled = true }],
            MountPoints = [new MountPointDef { Id = CycleRig.MountPointId, Name = "Data", Path = "Data" }],
            GameId = gameId,
            ProfileName = CycleRig.Profile,
        });
        Assert.True(mounted.IsSuccess, mounted.ErrorMessage);
        CycleRig.Write(Path.Combine(gameFolder, "Data", Added), "added by the game");
        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);
    }

    private async Task<CycleRig> AGameAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.FolderModName, "overhaul.esp"), "overhaul");
        await rig.Decisions.RememberAsync(CycleRig.GameId, Added, FileDisposition.Capture);
        return rig;
    }

    private static Task<long> AProfileAsync(CycleRig rig, long gameId, string name)
    {
        var mod = Path.Combine(rig.Mods, CycleRig.FolderModName);
        return rig.Profiles.SaveProfileAsync(new Profile
        {
            Name = name,
            GameId = gameId,
            Mods = [new Mod(CycleRig.FolderModName, mod, 0) { IsEnabled = true }],
        });
    }
}
