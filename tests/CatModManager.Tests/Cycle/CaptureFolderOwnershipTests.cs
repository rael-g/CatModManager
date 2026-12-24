using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.VirtualFileSystem;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>A capture folder belongs to one profile of the game, whatever the names would spell.</summary>
[Integration]
public sealed class CaptureFolderOwnershipTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Owned_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaTheory]
    [InlineData("A:B", "A_B")]
    [InlineData("Modded", "modded")]
    public async Task ProfilesWhoseNamesSpellTheSameFolderGetOneEach(string first, string second)
    {
        var rig = await AGameAsync();
        var one = await AProfileAsync(rig, first);
        var two = await AProfileAsync(rig, second);
        var app = await App.StartAsync(rig);

        await PlayAsync(rig, app, one, "one.log", close: false);
        await PlayAsync(rig, app, two, "two.log", close: true);

        var ofOne = await CaptureFolderOfAsync(rig, one);
        var ofTwo = await CaptureFolderOfAsync(rig, two);
        Assert.NotEqual(ofOne, ofTwo, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(["one.log"], FilesIn(ofOne));
        Assert.Equal(["two.log"], FilesIn(ofTwo));
    }

    [AvaloniaFact]
    public async Task ARenamedProfileKeepsItsFolderAndTheOldNameGetsAnother()
    {
        var rig = await AGameAsync();
        var renamed = await AProfileAsync(rig, "Hard");
        var app = await App.StartAsync(rig);
        await PlayAsync(rig, app, renamed, "before.log", close: false);
        var folder = await CaptureFolderOfAsync(rig, renamed);

        await rig.Profiles.RenameProfileAsync(renamed, "Harder");
        var newcomer = await AProfileAsync(rig, "Hard");
        app = await App.StartAsync(new CycleRig(_root));
        await PlayAsync(rig, app, newcomer, "newcomer.log", close: false);
        await PlayAsync(rig, app, renamed, "after.log", close: false);

        Assert.Equal(folder, await CaptureFolderOfAsync(rig, renamed));
        Assert.Equal(["after.log", "before.log"], FilesIn(folder));
        var other = await CaptureFolderOfAsync(rig, newcomer);
        Assert.NotEqual(folder, other);
        Assert.Equal(["newcomer.log"], FilesIn(other));
    }

    [AvaloniaFact]
    public async Task ACopyDoesNotWriteIntoAFolderAnotherProfileHolds()
    {
        var rig = await AGameAsync();
        var holder = await AProfileAsync(rig, "Hard copy");
        var source = await AProfileAsync(rig, "Hard");
        var app = await App.StartAsync(rig);
        await PlayAsync(rig, app, holder, "holder.log", close: false);
        var held = await CaptureFolderOfAsync(rig, holder);
        await rig.Profiles.RenameProfileAsync(holder, "Kept");
        app = await App.StartAsync(new CycleRig(_root));
        await PlayAsync(rig, app, source, "source.log", close: false);

        await app.ProfileManager.DuplicateProfile();

        var copy = app.ProfileManager.CurrentProfile!;
        Assert.Equal("Hard copy", copy.Name);
        Assert.Equal(["holder.log"], FilesIn(held));
        var own = await CaptureFolderOfAsync(rig, copy.Id);
        Assert.NotEqual(held, own);
        Assert.Equal(["source.log"], FilesIn(own));
    }

    [AvaloniaFact]
    public async Task AFolderStaysTheCaptureTargetAfterTheProfileHoldingThePlainNameIsDeleted()
    {
        var rig = await AGameAsync();
        var holder = await AProfileAsync(rig, "A:B");
        var mounted = await AProfileAsync(rig, "A_B");
        var app = await App.StartAsync(rig);
        await PlayAsync(rig, app, holder, "holder.log", close: false);
        Assert.True(await app.ProfileManager.SwitchToAsync(mounted));
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        await rig.Decisions.RememberAsync(CycleRig.GameId, "kept.log", FileDisposition.Capture);
        CycleRig.Write(Path.Combine(rig.Data, "kept.log"), "kept");
        await rig.Profiles.DeleteProfileAsync(holder);

        Assert.True((await app.Vfs.UnmountAsync()).IsSuccess);

        Assert.Equal(["kept.log"], FilesIn(await CaptureFolderOfAsync(rig, mounted)));
    }

    [Fact]
    public async Task WhatAStandingMountRecordsIsNotOfferedToAnotherProfile()
    {
        var rig = await AGameAsync();
        await AProfileAsync(rig, "A:B");
        await AProfileAsync(rig, "A_B");
        var first = new MountOwner(CycleRig.GameId, "A:B");
        var mounted = await rig.Vfs.MountAsync(new MountOptions
        {
            GameFolderPath = rig.GamePath,
            OverwriteFolderPath = rig.Mods,
            ActiveMods = [new Mod("mod", Path.Combine(rig.Mods, CycleRig.FolderModName), 0) { IsEnabled = true }],
            MountPoints = [new MountPointDef { Id = CycleRig.MountPointId, Name = "Data", Path = "Data" }],
            GameId = first.GameId,
            ProfileName = first.ProfileName,
        });
        Assert.True(mounted.IsSuccess, mounted.ErrorMessage);

        var ofTheMounted = await rig.Vfs.CaptureFolderForAsync(rig.Mods, first, CycleRig.MountPointId);
        var ofTheOther = await rig.Vfs.CaptureFolderForAsync(
            rig.Mods, new MountOwner(CycleRig.GameId, "A_B"), CycleRig.MountPointId);

        Assert.NotEqual(ofTheMounted, ofTheOther);
    }

    private static string[] FilesIn(string folder) =>
        Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order().ToArray();

    private static async Task<string> CaptureFolderOfAsync(CycleRig rig, long profile) =>
        Assert.Single(
            (await rig.Profiles.LoadProfileAsync(profile))!.Mods.Select(m => m.ModRootPath),
            path => Path.GetFileName(path).StartsWith("[overwrite]", StringComparison.Ordinal));

    /// <summary>Opens the profile, mounts it, lets the game write a file and takes it down.</summary>
    private static async Task PlayAsync(CycleRig rig, MainWindowViewModel app, long profile, string file, bool close)
    {
        await app.ProfileManager.RefreshListAsync(app.ProfileManager.CurrentProfile?.Id);
        Assert.True(await app.ProfileManager.SwitchToAsync(profile));
        Assert.True((await app.Vfs.MountAsync()).IsSuccess);
        await rig.Decisions.RememberAsync(CycleRig.GameId, file, FileDisposition.Capture);
        CycleRig.Write(Path.Combine(rig.Data, file), file);

        if (close) await app.Shutdown();
        else Assert.True((await app.Vfs.UnmountAsync()).IsSuccess);
    }

    private async Task<CycleRig> AGameAsync()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        CycleRig.Write(Path.Combine(rig.Mods, CycleRig.FolderModName, "overhaul.esp"), "overhaul");
        return rig;
    }

    private static Task<long> AProfileAsync(CycleRig rig, string name)
    {
        var mod = Path.Combine(rig.Mods, CycleRig.FolderModName);
        return rig.Profiles.SaveProfileAsync(new Profile
        {
            Name = name,
            GameId = CycleRig.GameId,
            Mods = [new Mod(CycleRig.FolderModName, mod, 0) { IsEnabled = true }],
        });
    }
}
