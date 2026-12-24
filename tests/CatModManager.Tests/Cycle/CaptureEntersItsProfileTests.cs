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

/// <summary>
/// A profile's list is the only owner of its capture folder, so a capture for a profile that is not
/// on screen has to enter that list as it happens: nothing adopts the folder later.
/// </summary>
[Integration]
public sealed class CaptureEntersItsProfileTests : IDisposable
{
    private const string Mounted = CycleRig.Profile;
    private const string Selected = "Other";
    private const string Added = "added.log";

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Enters_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMountedProfileListsTheFolderAndDeploysIt(bool answeredBefore)
    {
        var (rig, mountedId, selectedId) = await ASessionThatDiedAsync();
        if (answeredBefore)
            await rig.Decisions.RememberAsync(CycleRig.GameId, Added, FileDisposition.Capture);
        var selectedBefore = await ListOfAsync(rig, selectedId);

        var screen = new ScreenOf(rig, CycleRig.GameId, Selected);
        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);
        await screen.Coordinator.ReviewWhatAppearedAsync();

        var list = (await rig.Profiles.LoadProfileAsync(mountedId))!.Mods;
        var folder = list[0];
        Assert.Equal(rig.Capture, folder.ModRootPath);
        Assert.True(folder.IsEnabled);
        Assert.True(folder.IsPinned);
        Assert.Equal(CycleRig.MountPointId, folder.MountPointId);
        Assert.All(list.Skip(1).Where(m => m.IsEnabled), m => Assert.True(m.Priority < folder.Priority));
        Assert.Equal(selectedBefore, await ListOfAsync(rig, selectedId));
        Assert.DoesNotContain(rig.Capture, screen.Refreshed);

        var mounted = await rig.Vfs.MountAsync(new MountOptions
        {
            GameFolderPath = rig.GamePath,
            ActiveMods = list.Where(m => m.IsEnabled).ToList(),
            MountPoints = [new MountPointDef { Id = CycleRig.MountPointId, Name = "Data", Path = "Data" }],
            WorkingFolders = [rig.Mods],
            GameId = CycleRig.GameId,
            OverwriteFolderPath = rig.Mods,
            ProfileName = Mounted,
        });
        Assert.True(mounted.IsSuccess, mounted.ErrorMessage);
        Assert.Equal("added by the game", File.ReadAllText(Path.Combine(rig.Data, Added)));
    }

    [AvaloniaFact]
    public async Task AMountOfAProfileThatIsGoneIsCapturedForTheOneOnScreen()
    {
        var (rig, mountedId, selectedId) = await ASessionThatDiedAsync();
        await rig.Profiles.DeleteProfileAsync(mountedId);
        var selectedBefore = await ListOfAsync(rig, selectedId);

        var screen = new ScreenOf(rig, CycleRig.GameId, Selected);
        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);
        await screen.Coordinator.ReviewWhatAppearedAsync();

        var selected = OverwriteFolder.PathFor(rig.Mods, Selected, CycleRig.MountPointId);
        Assert.True(File.Exists(Path.Combine(selected, Added)));
        Assert.Contains(selected, screen.Refreshed);
        Assert.Equal(selectedBefore, await ListOfAsync(rig, selectedId));
    }

    private async Task<(CycleRig Restarted, long MountedId, long SelectedId)> ASessionThatDiedAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        var mountedId = await SaveProfileAsync(rig, Mounted, CycleRig.FolderModName);
        var selectedId = await SaveProfileAsync(rig, Selected, CycleRig.ArchiveModName);

        await rig.MountAsync(winner: CycleRig.FolderModName);
        CycleRig.Write(Path.Combine(rig.Data, Added), "added by the game");

        var restarted = new CycleRig(_root);
        Assert.NotEmpty(restarted.Vfs.AdoptExistingMounts());
        return (restarted, mountedId, selectedId);
    }

    private static async Task<long> SaveProfileAsync(CycleRig rig, string name, string mod)
    {
        var folder = Path.Combine(rig.Mods, mod);
        CycleRig.Write(Path.Combine(folder, mod + ".esp"), mod);
        var saved = (await rig.Profiles.ListProfilesAsync(CycleRig.GameId)).FirstOrDefault(p => p.Name == name);
        return await rig.Profiles.SaveProfileAsync(new Profile
        {
            Id = saved?.Id ?? 0,
            Name = name,
            GameId = CycleRig.GameId,
            Mods = [new Mod(mod, folder, 0) { IsEnabled = true }],
        });
    }

    private static async Task<string[]> ListOfAsync(CycleRig rig, long profileId) =>
        (await rig.Profiles.LoadProfileAsync(profileId))!.Mods
            .Select(m => $"{m.ModRootPath} {m.IsEnabled} {m.IsPinned} {m.Priority} {m.MountPointId}")
            .ToArray();
}
