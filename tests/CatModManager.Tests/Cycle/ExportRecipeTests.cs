using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

[Integration]
public sealed class ExportRecipeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-export-" + Path.GetRandomFileName());
    private AppSessionState _session = new();
    private readonly FakeSource _first = new("first");
    private readonly FakeSource _second = new("second");
    private readonly List<string> _waiting = [];
    private CycleRig _rig = null!;
    private MainWindowViewModel _app = null!;
    private SqliteInstallDataStore _store = null!;

    private string Saved => Path.Combine(_root, "profile.cmmrecipe");

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaTheory]
    [InlineData(true, true, ExportState.Complete)]
    [InlineData(false, true, ExportState.NoOrigin)]
    [InlineData(true, false, ExportState.NoResult)]
    [InlineData(false, false, ExportState.Neither)]
    public async Task EachModIsInTheStateOfWhatIsKnownOfIt(bool origin, bool result, ExportState state)
    {
        await StartAsync();
        var mod = await InstallAsync("Armour", "a");
        await RecordAsync(mod, Data(origin, result));

        var report = (await ExamineAsync()).Report;

        Assert.Equal(state, Assert.Single(report.Mods).State);
    }

    [AvaloniaFact]
    public async Task AModOfSeveralPackagesIsInTheWorstStateAmongThem()
    {
        await StartAsync();
        var mod = await InstallAsync("Armour", "a");
        await RecordAsync(mod, Data(origin: true, result: true), Data(origin: false, result: true));

        Assert.Equal(ExportState.NoOrigin, Assert.Single((await ExamineAsync()).Report.Mods).State);
    }

    [AvaloniaFact]
    public async Task AModAddedByHandIsNeitherAndCannotTellWhetherItWasChanged()
    {
        await StartAsync();
        CycleRig.Write(Path.Combine(_rig.Mods, "By Hand", "file"), "x");
        await _session.RescanModsAction!();
        _app.Library.AllMods.Single().IsEnabled = true;

        var mod = Assert.Single((await ExamineAsync()).Report.Mods);

        Assert.Equal(ExportState.Neither, mod.State);
        Assert.Null(mod.Changes);
    }

    [AvaloniaFact]
    public async Task ModsChangedByHandAreNamedWithTheirFiles()
    {
        await StartAsync();
        var edited = await InstallAsync("Edited", "kept", "gone", "edited");
        await InstallAsync("Untouched", "kept");
        CycleRig.Write(Path.Combine(edited.ModRootPath, "new"), "by hand");
        CycleRig.Write(Path.Combine(edited.ModRootPath, "edited"), "a longer text");
        File.Delete(Path.Combine(edited.ModRootPath, "gone"));

        var mods = (await ExamineAsync()).Report.Mods;

        var changes = mods.Single(m => m.Name == "Edited").Changes!;
        Assert.Equal(["new"], changes.Added);
        Assert.Equal(["gone"], changes.Missing);
        Assert.Equal(["edited"], changes.Modified);
        Assert.False(mods.Single(m => m.Name == "Untouched").Changes!.Any);
    }

    [AvaloniaFact]
    public async Task TheFileHoldsTheEnabledModsInOrderAndNoTraceOfADisabledOne()
    {
        await StartAsync();
        await InstallAsync("Under", "u");
        var hidden = await InstallAsync("Secret Plans", "secretfile");
        var over = await InstallAsync("Over", "o");
        hidden.IsEnabled = false;
        _app.Library.SetPinned(over, true);
        over.JoinGroup("Looks");

        await (await ExamineAsync()).SaveAsync(Saved, [], default);

        var recipe = RecipeArchive.Read(Saved, new RecipeLimits(long.MaxValue)).Recipe;
        Assert.Equal(_app.Library.AllMods.Where(m => m.IsEnabled).Select(m => m.Name), recipe.Mods.Select(m => m.Name));
        var first = recipe.Mods.Single(m => m.Name == "Over");
        Assert.True(first.Pinned);
        Assert.Equal(["Looks"], first.Groups);
        Assert.Equal("Data", recipe.MountPoints[first.MountPoint!.Value].Path);
        Assert.DoesNotContain("Secret", Text(Saved));
        Assert.DoesNotContain("secretfile", Text(Saved));
    }

    [AvaloniaFact]
    public async Task PluginDataThatCannotBeTrimmedIsLeftOutAndNamed()
    {
        await StartAsync();
        var data = _rig.PluginData.For("careless");
        data.Set(_app.ProfileManager.CurrentProfile!.Id, "names", new List<string> { "sleeper" });
        data.ForRecipes((_, _, _) => throw new InvalidOperationException("cannot tell"));

        var draft = await ExamineAsync();
        await draft.SaveAsync(Saved, [], default);

        Assert.Contains("data of the plugin 'careless'", draft.Report.Withheld);
        Assert.DoesNotContain("sleeper", Text(Saved));
    }

    [AvaloniaFact]
    public async Task DataOfAPluginThatIsNotLoadedIsLeftOutAndNamed()
    {
        await StartAsync();
        new SqlitePluginDataStore(new AppDatabase(new TempPathService(_rig.AppData)), _rig.Log).For("absent")
            .Set(_app.ProfileManager.CurrentProfile!.Id, "names", new List<string> { "sleeper" });

        var draft = await ExamineAsync();
        await draft.SaveAsync(Saved, [], default);

        Assert.Contains("data of the plugin 'absent', which is not loaded", draft.Report.Withheld);
        Assert.DoesNotContain("sleeper", Text(Saved));
    }

    [AvaloniaFact]
    public async Task NoAbsolutePathIsInTheFileAndAModNamedLikeTheUserKeepsItsName()
    {
        await StartAsync();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var user = Path.GetFileName(home);
        var mod = await InstallAsync(user, "a");
        var data = Data(origin: true, result: true) with
        {
            Choices = new InstallerChoices("Fomod", $$"""{ "preset": "{{Path.Combine(home, "preset")}}" }"""),
        };
        await RecordAsync(mod, data);
        _rig.PluginData.For("some.plugin").Set(1, "tool", Path.Combine(_root, "tool"));
        _rig.PluginData.For("some.plugin").Set(1, "order", "kept");

        var draft = await ExamineAsync();
        await draft.SaveAsync(Saved, [], default);

        var text = Text(Saved);
        Assert.DoesNotContain(_root, text);
        Assert.DoesNotContain(home, text);
        var recipe = RecipeArchive.Read(Saved, new RecipeLimits(long.MaxValue)).Recipe;
        Assert.Equal(user, Assert.Single(recipe.Mods).Name);
        Assert.Equal(["order"], recipe.PluginData["some.plugin"].Keys);
        Assert.Equal(
            [$"the installer choices of '{user}'", "data of the plugin 'some.plugin'"], draft.Report.Withheld);
    }

    [AvaloniaFact]
    public async Task OverridesGoOnlyWhenTheirFolderIsChosen()
    {
        await StartAsync();
        await InstallAsync("Armour", "a");
        var captures = await CaptureAsync("saves/slot", "kept by the game");

        var draft = await ExamineAsync();

        var folder = Assert.Single(draft.Report.Overrides);
        Assert.Equal((1, "kept by the game".Length, "Data"), (folder.Files, folder.Bytes, folder.MountPoint));
        Assert.Equal("Armour", Assert.Single(draft.Report.Mods).Name);

        await draft.SaveAsync(Saved, [], default);
        Assert.Empty(RecipeArchive.Read(Saved, new RecipeLimits(long.MaxValue)).Files);

        await draft.SaveAsync(Saved, [folder.Id], default);
        Assert.Equal(["files/0/saves/slot"], RecipeArchive.Read(Saved, new RecipeLimits(long.MaxValue)).Files);

        captures.IsEnabled = false;
        Assert.Empty((await ExamineAsync()).Report.Overrides);
    }

    [AvaloniaFact]
    public async Task ARowWithNoInstallFinishedAndTheDownloadsWaitedForAreNamedAndLeftOut()
    {
        await StartAsync();
        var mod = await InstallAsync("Armour", "a");
        mod.AwaitsFirstInstall = true;
        _waiting.Add("Coming Soon");

        var draft = await ExamineAsync();
        await draft.SaveAsync(Saved, [], default);

        Assert.Equal(["Armour"], draft.Report.NotInstalled);
        Assert.Equal(["Coming Soon"], draft.Report.Waiting);
        Assert.Empty(RecipeArchive.Read(Saved, new RecipeLimits(long.MaxValue)).Recipe.Mods);
    }

    [AvaloniaFact]
    public async Task ACancelledExportWritesNoneOfTheFileAndKeepsTheOneThatWasThere()
    {
        await StartAsync();
        await InstallAsync("Armour", "a");
        var draft = await ExamineAsync();
        File.WriteAllText(Saved, "the one before");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => draft.SaveAsync(Saved, [], new CancellationToken(canceled: true)));

        Assert.Equal("the one before", File.ReadAllText(Saved));
        Assert.Equal([Saved], Directory.GetFiles(_root, "*.cmmrecipe*"));
    }

    [AvaloniaTheory]
    [InlineData("first:other.zip", "first/other.zip")]
    [InlineData("first:other.zip first:ARMOUR.zip second:more.zip", "first/ARMOUR.zip")]
    [InlineData("first:other.zip second:more.zip", null)]
    [InlineData("", null)]
    public async Task RecogniseTakesTheOnlyAnswerOrTheOneNamedLikeThePackage(string found, string? taken)
    {
        await StartAsync();
        var mod = await InstallAsync("Armour", "a");
        foreach (var source in new[] { _first, _second })
        {
            var files = found.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(f => f.Split(':')).Where(f => f[0] == source.Id)
                .Select(f => new RecognisedFile($"{f[0]}/{f[1]}", f[1])).ToList();
            source.Recognises = (_, _) => Task.FromResult<IReadOnlyList<RecognisedFile>>(files);
        }
        var draft = await ExamineAsync();
        Assert.Equal(1, draft.Report.Unrecognised);

        var recognition = await draft.RecogniseAsync(null, default);

        var data = Assert.Single(await _store.LoadAsync(CycleRig.GameId, mod.ModRootPath));
        Assert.Equal(taken, data.Origin?.Reference);
        Assert.Equal((1, taken == null ? 0 : 1), (recognition.Asked, recognition.Found));
        Assert.Empty(recognition.Unreachable);
        Assert.Equal(taken == null ? ExportState.NoOrigin : ExportState.Complete, draft.Report.Mods.Single().State);
        Assert.Equal([data.Package!.Md5], _first.Asked);
    }

    [AvaloniaFact]
    public async Task ASourceThatCannotBeReachedIsReportedOnceAndChangesNothing()
    {
        await StartAsync();
        var mod = await InstallAsync("Armour", "a");
        await InstallAsync("Boots", "b");
        _first.Recognises = (_, _) => throw new InvalidOperationException("offline");
        var draft = await ExamineAsync();

        var alone = new RecipeExporter(_store, _rig.PluginData, () => [_first], _rig.Log);
        var recognition = await (await alone.ExamineAsync(_session.ReadProfileSnapshot!()!, default))
            .RecogniseAsync(null, default);

        Assert.Equal(["Fake first: offline"], recognition.Unreachable);
        Assert.Single(_first.Asked);
        Assert.Null(Assert.Single(await _store.LoadAsync(CycleRig.GameId, mod.ModRootPath)).Origin);
        Assert.Equal(2, draft.Report.Unrecognised);
    }

    [AvaloniaFact]
    public async Task ASourceThatCannotBeReachedDoesNotKeepTheOthersFromAnswering()
    {
        await StartAsync();
        var mod = await InstallAsync("Armour", "a");
        _first.Recognises = (_, _) => throw new InvalidOperationException("offline");
        _second.Recognises = (_, _) => Task.FromResult<IReadOnlyList<RecognisedFile>>([new("second/1", "x")]);

        var recognition = await (await ExamineAsync()).RecogniseAsync(null, default);

        Assert.Equal((1, 1), (recognition.Found, recognition.Unreachable.Count));
        Assert.Equal("second", (await _store.LoadAsync(CycleRig.GameId, mod.ModRootPath))[0].Origin!.Source);
    }

    [AvaloniaFact]
    public async Task WhatWasRecognisedIsNotAskedAgain()
    {
        await StartAsync();
        await InstallAsync("Armour", "a");
        _first.Recognises = (_, _) => Task.FromResult<IReadOnlyList<RecognisedFile>>([new("first/1", "x")]);
        await (await ExamineAsync()).RecogniseAsync(null, default);

        Assert.Equal(0, (await ExamineAsync()).Report.Unrecognised);
    }

    private async Task StartAsync()
    {
        _rig = new CycleRig(_root);
        await _rig.CreateGameAsync();
        _app = await App.StartAsync(_rig, _session);
        _store = new SqliteInstallDataStore(new AppDatabase(new TempPathService(_rig.AppData)));
    }

    private Task<IExportDraft> ExamineAsync() =>
        new RecipeExporter(_store, _rig.PluginData, () => [_first, _second], _rig.Log) { Waiting = _ => _waiting }
            .ExamineAsync(_session.ReadProfileSnapshot!()!, default);

    private async Task<Mod> InstallAsync(string name, params string[] files)
    {
        var packed = Path.Combine(_root, "packed", name);
        foreach (var file in files) CycleRig.Write(Path.Combine(packed, file), file);
        var package = Path.Combine(_root, name + ".zip");
        ZipFile.CreateFromDirectory(packed, package);

        await _app.Installer.InstallAsync(new InstallRequest(package));
        var mod = _app.Library.AllMods.Single(m => m.Name == name);
        mod.IsEnabled = true;
        await _app.ProfileManager.FinishSavesAsync();
        return mod;
    }

    private static InstallData Data(bool origin, bool result) => new()
    {
        Package = new InstallPackage("Armour.zip", 1, new string('a', 64), new string('b', 32)),
        Origin = origin ? new ModOrigin("first", "first/1") : null,
        Result = result ? [new FileMove("a", "a")] : null,
    };

    private async Task RecordAsync(Mod mod, params InstallData[] packages)
    {
        await _store.SaveAsync(CycleRig.GameId, mod, packages[0]);
        foreach (var package in packages.Skip(1)) await _store.AppendAsync(CycleRig.GameId, mod, package);
    }

    /// <summary>A capture folder of the profile, as an unmount that kept a file leaves it.</summary>
    private async Task<Mod> CaptureAsync(string file, string text)
    {
        CycleRig.Write(Path.Combine(_rig.Capture, file), text);
        var profile = _app.ProfileManager.CurrentProfile!.Id;
        await _rig.Overwrites.RegisterAsync(CycleRig.GameId, _rig.Capture, CycleRig.MountPointId, profile);
        await _rig.Profiles.AddCaptureFolderAsync(profile, _rig.Capture, CycleRig.MountPointId);
        // A profile takes a capture folder in when it is opened.
        _app = await App.StartAsync(_rig, _session = new());

        var captures = _app.Library.AllMods.Single(m => m.IsOverwrite);
        captures.IsEnabled = true;
        return captures;
    }

    private static string Text(string recipe)
    {
        using var zip = ZipFile.OpenRead(recipe);
        return string.Join('\n', zip.Entries.Select(entry =>
        {
            using var reader = new StreamReader(entry.Open());
            return entry.FullName + '\n' + reader.ReadToEnd();
        }));
    }
}
