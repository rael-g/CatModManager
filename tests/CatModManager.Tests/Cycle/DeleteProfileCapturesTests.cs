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

/// <summary>What deleting a profile takes off the disk: only the captures that are its own.</summary>
[Integration]
public sealed class DeleteProfileCapturesTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Discard_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task OnlyWhatIsTheProfilesOwnLeavesTheDisk()
    {
        var (rig, gone, stays) = await AGameAsync();
        var otherGame = await rig.CreateOtherGameAsync();
        var theirs = await rig.Profiles.SaveProfileAsync(new Profile { Name = "Theirs", GameId = otherGame });

        var owned         = await AFolderAsync(rig, "owned", owner: gone, gone);
        var ownedUnlisted = await AFolderAsync(rig, "owned unlisted", owner: gone);
        var anothers      = await AFolderAsync(rig, "another's", owner: stays, gone, stays);
        var onlyListed    = await AFolderAsync(rig, "ownerless", owner: 0, gone);
        var sharedList    = await AFolderAsync(rig, "ownerless, two lists", owner: 0, gone, stays);
        var otherGames    = await AFolderAsync(rig, "another game's", owner: 0, gone);
        await rig.Overwrites.RegisterAsync(otherGame, otherGames, CycleRig.MountPointId, theirs);

        await DeleteAsync(rig, gone);

        Assert.False(Directory.Exists(owned), "Its own, listed, stayed.");
        Assert.False(Directory.Exists(ownedUnlisted), "Its own, unlisted, stayed.");
        Assert.False(Directory.Exists(onlyListed), "Nobody else's, listed by it alone, stayed.");
        Assert.True(File.Exists(Path.Combine(anothers, "kept.log")), "Another profile's was deleted.");
        Assert.True(File.Exists(Path.Combine(sharedList, "kept.log")), "One another profile lists was deleted.");
        Assert.True(File.Exists(Path.Combine(otherGames, "kept.log")), "Another game's was deleted.");

        var records = await rig.Overwrites.LoadAsync(CycleRig.GameId);
        Assert.Equal(new[] { anothers, sharedList, otherGames }.Order(), records.Keys.Order());
        var listed = (await rig.Profiles.LoadProfileAsync(stays))!.Mods.Select(m => m.ModRootPath);
        Assert.Contains(anothers, listed);
        Assert.Contains(sharedList, listed);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFolderThatWouldNotBeDeletedStaysRecordedAsTheProfiles(bool hadAnOwner)
    {
        var (rig, gone, _) = await AGameAsync();
        var folder = await AFolderAsync(rig, "stuck", owner: hadAnOwner ? gone : 0, gone);

        using (new Stuck(Path.Combine(folder, "kept.log")))
            await DeleteAsync(rig, gone);

        Assert.True(File.Exists(Path.Combine(folder, "kept.log")));
        Assert.Contains((folder, gone), await rig.Overwrites.OwnersAsync());
        Assert.DoesNotContain(await rig.Profiles.ListProfilesAsync(CycleRig.GameId), p => p.Id == gone);
    }

    private static async Task DeleteAsync(CycleRig rig, long profile)
    {
        var app = await App.StartAsync(rig);
        await app.ProfileManager.RefreshListAsync(app.ProfileManager.CurrentProfile?.Id);
        Assert.True(await app.ProfileManager.SwitchToAsync(profile));
        await app.ProfileManager.DeleteProfile();
    }

    private static async Task<string> AFolderAsync(CycleRig rig, string name, long owner, params long[] listers)
    {
        var folder = Path.Combine(rig.Mods, $"[overwrite] {name} \u2014 data");
        CycleRig.Write(Path.Combine(folder, "kept.log"), name);
        await rig.Overwrites.RegisterAsync(CycleRig.GameId, folder, CycleRig.MountPointId, owner);
        foreach (var lister in listers)
            await rig.Profiles.AddCaptureFolderAsync(lister, folder, CycleRig.MountPointId);
        return folder;
    }

    private async Task<(CycleRig Rig, long Gone, long Stays)> AGameAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        var gone = await rig.Profiles.SaveProfileAsync(new Profile { Name = "Gone", GameId = CycleRig.GameId });
        var stays = Assert.Single(await rig.Profiles.ListProfilesAsync(CycleRig.GameId), p => p.Id != gone).Id;
        return (rig, gone, stays);
    }
}
