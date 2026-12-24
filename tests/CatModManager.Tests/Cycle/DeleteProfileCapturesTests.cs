using System;
using System.Collections.Generic;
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
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task AFolderThatWouldNotBeDeletedKeepsTheProfile(bool owned, bool listed)
    {
        var (rig, gone, _) = await AGameAsync();
        var deleted = await AFolderAsync(rig, "deleted", owner: gone, gone);
        var stuck = await AFolderAsync(rig, "stuck", owner: owned ? gone : 0, listed ? [gone] : []);
        var app = await OpenAsync(rig, gone);
        var told = Told(app);

        using (new Stuck(Path.Combine(stuck, "kept.log")))
        {
            // The list is deleted in its own order, so the stuck folder goes last on screen.
            app.Library.AllMods.Move(IndexOf(app, deleted), 0);
            await app.ProfileManager.DeleteProfile();
        }

        Assert.Contains(await rig.Profiles.ListProfilesAsync(CycleRig.GameId), p => p.Id == gone);
        Assert.Equal(gone, app.ProfileManager.CurrentProfile?.Id);
        Assert.False(Directory.Exists(deleted));
        Assert.True(File.Exists(Path.Combine(stuck, "kept.log")));
        Assert.Equal([stuck], (await rig.Profiles.LoadProfileAsync(gone))!.Mods.Select(m => m.ModRootPath));
        Assert.Equal([stuck], app.Library.AllMods.Select(m => m.ModRootPath));
        Assert.Equal(listed, Assert.Single(app.Library.AllMods).IsEnabled);
        Assert.Contains((stuck, gone), await rig.Overwrites.OwnersAsync());
        Assert.Contains(stuck, Assert.Single(told));
        Assert.Contains(stuck, app.StatusMessage);

        await app.ProfileManager.DeleteProfile();

        Assert.False(Directory.Exists(stuck));
        Assert.DoesNotContain(await rig.Profiles.ListProfilesAsync(CycleRig.GameId), p => p.Id == gone);
    }

    [AvaloniaFact]
    public async Task AFolderOutsideTheModsFolderStaysOnDiskAndTheProfileGoes()
    {
        var (rig, gone, _) = await AGameAsync();
        var outside = await AFolderAsync(rig, "outside", owner: gone, Path.Combine(_root, "elsewhere"), gone);
        var app = await OpenAsync(rig, gone);
        var told = Told(app);

        await app.ProfileManager.DeleteProfile();

        Assert.True(File.Exists(Path.Combine(outside, "kept.log")));
        Assert.DoesNotContain(await rig.Profiles.ListProfilesAsync(CycleRig.GameId), p => p.Id == gone);
        Assert.Empty(await rig.Overwrites.LoadAsync(CycleRig.GameId));
        Assert.Contains(outside, Assert.Single(told));
        Assert.Contains(outside, app.StatusMessage);
    }

    [AvaloniaFact]
    public async Task AFolderOutsideTheModsFolderStaysListedByTheProfileThatAlsoListsIt()
    {
        var (rig, gone, stays) = await AGameAsync();
        var outside = await AFolderAsync(
            rig, "shared outside", owner: gone, Path.Combine(_root, "elsewhere"), gone, stays);

        await DeleteAsync(rig, gone);

        Assert.DoesNotContain(await rig.Profiles.ListProfilesAsync(CycleRig.GameId), p => p.Id == gone);
        Assert.Contains(outside, (await rig.Profiles.LoadProfileAsync(stays))!.Mods.Select(m => m.ModRootPath));
        Assert.Contains(outside, (await rig.Overwrites.LoadAsync(CycleRig.GameId)).Keys);
        Assert.DoesNotContain(await rig.Overwrites.OwnersAsync(), o => o.Path == outside);
    }

    private static int IndexOf(MainWindowViewModel app, string folder) =>
        app.Library.AllMods.IndexOf(app.Library.AllMods.Single(m => m.ModRootPath == folder));

    private static List<string> Told(MainWindowViewModel app)
    {
        var told = new List<string>();
        app.Tell = (_, detail) =>
        {
            told.Add(detail);
            return Task.CompletedTask;
        };
        return told;
    }

    private static async Task<MainWindowViewModel> OpenAsync(CycleRig rig, long profile)
    {
        var app = await App.StartAsync(rig);
        await app.ProfileManager.RefreshListAsync(app.ProfileManager.CurrentProfile?.Id);
        Assert.True(await app.ProfileManager.SwitchToAsync(profile));
        return app;
    }

    private static async Task DeleteAsync(CycleRig rig, long profile) =>
        await (await OpenAsync(rig, profile)).ProfileManager.DeleteProfile();

    private static Task<string> AFolderAsync(CycleRig rig, string name, long owner, params long[] listers) =>
        AFolderAsync(rig, name, owner, rig.Mods, listers);

    private static async Task<string> AFolderAsync(
        CycleRig rig, string name, long owner, string parent, params long[] listers)
    {
        var folder = Path.Combine(parent, $"[overwrite] {name} \u2014 data");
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
