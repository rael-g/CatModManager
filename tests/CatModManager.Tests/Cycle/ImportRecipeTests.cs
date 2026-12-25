using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Imports;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Pictures;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using CatModManager.Ui.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CatModManager.Tests.Cycle;

[Integration]
public sealed class ImportRecipeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-import-app-" + Path.GetRandomFileName());
    private CycleRig _rig = null!;
    private MainWindowViewModel _app = null!;
    private IServiceProvider _services = null!;

    private ImportOutcome? _outcome;
    private long _imported;
    private string _failure = "";
    private string? _folder;

    private string Downloads => Path.Combine(_root, "downloads");

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task TheOpenGameAndTheOpenProfileKeepWhatAnImportGaveThem()
    {
        await StartAsync();
        var (_, entry) = Package("Armour", Downloads);
        var recipe = Recipe(new RecipeMod { Name = "Armour", Groups = ["Gear"], MountPoint = 0, Packages = [entry] })
            with { MountPoints = [new RecipeMountPoint("Extra", "extra")] };

        var profile = await ImportAsync(recipe);
        _app.GameConfig.SaveGame!();
        await _app.GameManager.SaveCurrentGameAsync();
        _app.ProfileManager.AutoSave();
        await _app.ProfileManager.FinishSavesAsync();

        var game = (await _rig.Games.LoadGameAsync(CycleRig.GameId))!;
        var added = Assert.Single(game.UserMountPoints, mp => mp.Name == "Extra");
        var listed = Assert.Single(_app.Library.AllMods, m => m.Name == "Armour");
        Assert.Equal((false, "Gear"), (listed.IsEnabled, listed.Group));
        var imported = Assert.Single((await _rig.Profiles.LoadProfileAsync(profile))!.Mods, m => m.Name == "Armour");
        Assert.Equal((true, "Gear", added.Id), (imported.IsEnabled, imported.Group, imported.MountPointId));
    }

    [AvaloniaFact]
    public async Task AModThatArrivesWhileItsProfileIsOpenIsEnabledOnTheScreenAndStaysSo()
    {
        await StartAsync();
        var (_, here) = Package("Here", Downloads);
        var (file, missing) = Package("Later", Path.Combine(_root, "elsewhere"));
        var profile = await ImportAsync(Recipe(
            new RecipeMod { Name = "Later", Packages = [missing] },
            new RecipeMod { Name = "Here", Packages = [here] }));
        await _app.ShowImportedAsync(profile);
        var downloads = _services.GetRequiredService<DownloadService>();

        await downloads.SupplyAsync(downloads.Items.Single(i => i.ForImport).Id, file);

        await ScreenSession.UntilAsync(
            () => _app.Library.AllMods.Any(m => m is { Name: "Later", IsEnabled: true }), "the mod is on the list");
        _app.ProfileManager.AutoSave();
        await _app.ProfileManager.FinishSavesAsync();
        var saved = (await _rig.Profiles.LoadProfileAsync(profile))!.Mods;
        Assert.Equal(["Later", "Here"], saved.Where(m => m.IsEnabled).Select(m => m.Name));
    }

    [AvaloniaFact]
    public async Task AModThatArrivesWhileAnotherProfileIsOpenIsEnabledInItsOwn()
    {
        await StartAsync();
        var (file, missing) = Package("Later", Path.Combine(_root, "elsewhere"));
        var profile = await ImportAsync(Recipe(new RecipeMod { Name = "Later", Packages = [missing] }));
        var shown = _app.ProfileManager.CurrentProfile!.Id;
        var downloads = _services.GetRequiredService<DownloadService>();

        await downloads.SupplyAsync(downloads.Items.Single(i => i.ForImport).Id, file);

        await ScreenSession.UntilAsync(
            () => _app.Library.AllMods.Any(m => m.Name == "Later"), "the mod is on the list of the open profile");
        _app.ProfileManager.AutoSave();
        await _app.ProfileManager.FinishSavesAsync();
        Assert.NotEqual(profile, shown);
        Assert.False(Assert.Single(_app.Library.AllMods, m => m.Name == "Later").IsEnabled);
        Assert.True(Assert.Single((await _rig.Profiles.LoadProfileAsync(profile))!.Mods, m => m.Name == "Later")
            .IsEnabled);
        Assert.DoesNotContain((await _rig.Profiles.LoadProfileAsync(shown))!.Mods,
            m => m is { Name: "Later", IsEnabled: true });
    }

    [AvaloniaFact]
    public async Task TheOpenGameDoesNotWriteBackTheMountPointsOfAFailedImport()
    {
        await StartAsync();
        var program = Path.Combine(_root, "loose.ini");
        File.WriteAllText(program, "x");
        var file = Path.Combine(_root, "shared.cmmrecipe");
        RecipeArchive.Write(file, Recipe() with { MountPoints = [new RecipeMountPoint("Extra", "extra")] },
            [new RecipeAttachment("files/0/loose.ini", program)]);
        using var opened = await _services.GetRequiredService<RecipeImport>().OpenAsync(CycleRig.GameId, file);
        File.Delete(opened!.Files.Single().Path);

        await Assert.ThrowsAnyAsync<IOException>(
            () => opened.ImportAsync("Shared", new HashSet<int>(), new Dictionary<int, string>()));
        _app.GameConfig.SaveGame!();
        await _app.GameManager.SaveCurrentGameAsync();

        Assert.DoesNotContain(_app.GameConfig.UserMountPoints, mp => mp.Name == "Extra");
        Assert.DoesNotContain((await _rig.Games.LoadGameAsync(CycleRig.GameId))!.UserMountPoints,
            mp => mp.Name == "Extra");
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MountPointsAreTakenFromAGameOpenOrNot(bool open)
    {
        await StartAsync();
        var game = open ? CycleRig.GameId : await _rig.CreateOtherGameAsync();
        var host = _services.GetRequiredService<IImportHost>();
        await host.AddMountPointsAsync(game, [new MountPointDef("added", "Added", "added")]);

        await host.RemoveMountPointsAsync(game, ["added"]);

        Assert.DoesNotContain((await _rig.Games.LoadGameAsync(game))!.UserMountPoints, mp => mp.Id == "added");
        Assert.DoesNotContain(_app.GameConfig.UserMountPoints, mp => mp.Id == "added");
    }

    [AvaloniaFact]
    public async Task AMountPointAModOnScreenIsAtStaysWithTheOpenGame()
    {
        await StartAsync();
        var host = _services.GetRequiredService<IImportHost>();
        await host.AddMountPointsAsync(CycleRig.GameId, [new MountPointDef("added", "Added", "added")]);
        var folder = Directory.CreateDirectory(Path.Combine(_rig.Mods, "Theirs")).FullName;
        _app.Library.AllMods.Add(new Mod("Theirs", folder, 0) { MountPointId = "added" });

        await host.RemoveMountPointsAsync(CycleRig.GameId, ["added"]);

        Assert.Contains(_app.GameConfig.UserMountPoints, mp => mp.Id == "added");
    }

    [AvaloniaFact]
    public async Task ImportWaitsForTheProgramsToBeTrustedAndShowsWhatTheRecipeSays()
    {
        await StartAsync();
        var program = Path.Combine(_root, "tool.exe");
        File.WriteAllText(program, "x");
        var model = Model(Recipe(new RecipeMod
        {
            Name = "Extra Hats", Optional = true,
            Packages = [Package("Hats", Downloads).Entry],
        }) with { Instructions = "Read me first.", MountPoints = [new RecipeMountPoint("Data", "Data")] },
            new RecipeAttachment("files/0/tool.exe", program));
        await model.LoadAsync();

        Assert.Equal("Read me first.", model.Instructions);
        Assert.True(model.HasPrograms);
        Assert.Contains(model.Rows, r => r is { Title: "Data: tool.exe", Depth: 1 });
        var optional = Assert.Single(model.Rows, r => r.CanCheck);
        Assert.False(optional.IsChecked);
        Assert.False(model.ImportCommand.CanExecute(null));

        model.TrustPrograms = true;
        Assert.True(model.ImportCommand.CanExecute(null));

        await model.ImportCommand.ExecuteAsync(null);

        Assert.Equal(ImportOutcome.Imported, _outcome);
        var enabled = (await _rig.Profiles.LoadProfileAsync(_imported))!.Mods.Where(m => m.IsEnabled);
        Assert.Equal(["shared overrides"], enabled.Select(m => m.Name));
    }

    [AvaloniaFact]
    public async Task AFolderOutsideTheGameIsAskedForBeforeImporting()
    {
        await StartAsync();
        var outside = Path.Combine(_root, "saves");
        var model = Model(Recipe() with { MountPoints = [new RecipeMountPoint("Saves", null)] });
        await model.LoadAsync();

        var folder = Assert.Single(model.Rows, r => r.Title == "Saves" && r.HasAction);
        Assert.False(model.ImportCommand.CanExecute(null));

        _folder = outside;
        folder.Action!.Execute(null);

        Assert.Equal(outside, folder.Detail);
        Assert.True(model.ImportCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task WhileImportCannotBeClickedALineSaysEverythingThatIsMissing()
    {
        await StartAsync();
        var program = Path.Combine(_root, "tool.exe");
        File.WriteAllText(program, "x");
        var model = Model(Recipe() with
        {
            MountPoints =
            [
                new RecipeMountPoint("Data", "Data"), new RecipeMountPoint("Saves", null),
                new RecipeMountPoint("Configs", null),
            ],
        }, new RecipeAttachment("files/0/tool.exe", program));
        Assert.Equal("", model.Missing);
        await model.LoadAsync();
        model.ProfileName = " ";

        Assert.Equal("Before importing: choose a folder for Saves and Configs, confirm the programs, " +
                     "name the profile.", model.Missing);

        _folder = Path.Combine(_root, "saves");
        model.Rows.Single(r => r is { Title: "Saves", HasAction: true }).Action!.Execute(null);
        model.TrustPrograms = true;
        Assert.Equal("Before importing: choose a folder for Configs, name the profile.", model.Missing);

        model.Rows.Single(r => r is { Title: "Configs", HasAction: true }).Action!.Execute(null);
        model.ProfileName = "Shared";
        Assert.Equal("", model.Missing);
        Assert.True(model.ImportCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task AFailureAfterTheProfileWasMadeLeavesNothingToImportAgain()
    {
        await StartAsync();
        var file = Path.Combine(_root, "shared.cmmrecipe");
        RecipeArchive.Write(file, Recipe());
        var model = new ImportRecipeViewModel(
            ct => _services.GetRequiredService<RecipeImport>().OpenAsync(CycleRig.GameId, file, ct),
            file, fromDownload: false,
            Screen() with { Imported = _ => throw new InvalidOperationException("the screen broke") });
        await model.LoadAsync();

        await model.ImportCommand.ExecuteAsync(null);

        Assert.Equal(ImportOutcome.Imported, _outcome);
        Assert.False(model.ImportCommand.CanExecute(null));
        Assert.Contains("the screen broke", _failure);
    }

    [AvaloniaFact]
    public async Task WhileItImportsTheWindowStaysAndKeepsWhatItCopiesFrom()
    {
        var host = new HeldHost(() => _app);
        await StartAsync(services => services.AddSingleton<IImportHost>(host));
        var loose = Path.Combine(_root, "loose.ini");
        File.WriteAllText(loose, "x");
        var file = Path.Combine(_root, "shared.cmmrecipe");
        RecipeArchive.Write(file, Recipe() with { MountPoints = [new RecipeMountPoint("Extra", "extra")] },
            [new RecipeAttachment("files/0/loose.ini", loose)]);
        var window = new ImportRecipeWindow(
            _app, _services.GetRequiredService<RecipeImport>(), file, fromDownload: true);
        window.Show();
        var model = (ImportRecipeViewModel)window.DataContext!;
        await ScreenSession.UntilAsync(() => model.ImportCommand.CanExecute(null), "the recipe is read");

        var importing = model.ImportCommand.ExecuteAsync(null);
        await host.Reached.Task;

        Assert.False(model.CancelCommand.CanExecute(null));
        Assert.False(model.InstallAsModCommand.CanExecute(null));
        window.Close();
        Assert.True(window.IsVisible);
        model.Dispose();

        host.Release.SetResult();
        await importing;

        var profile = Assert.Single(await _rig.Profiles.ListProfilesAsync(CycleRig.GameId), p => p.Name == "shared");
        var captures = Assert.Single((await _rig.Profiles.LoadProfileAsync(profile.Id))!.Mods, m => m.Name == "shared overrides");
        Assert.True(File.Exists(Path.Combine(captures.ModRootPath, "loose.ini")));
        Assert.False(window.IsVisible);
    }

    /// <summary>Holds an import at the middle of its preparation.</summary>
    private sealed class HeldHost(Func<MainWindowViewModel> shell) : IImportHost
    {
        private readonly UiImportHost _inner = new(shell);

        public TaskCompletionSource Reached { get; } = new();
        public TaskCompletionSource Release { get; } = new();

        public async Task AddMountPointsAsync(long gameId, IReadOnlyList<MountPointDef> mountPoints)
        {
            Reached.SetResult();
            await Release.Task;
            await _inner.AddMountPointsAsync(gameId, mountPoints);
        }

        public Task EditProfileAsync(long gameId, long profileId, Func<List<Mod>, Mod> edit) =>
            _inner.EditProfileAsync(gameId, profileId, edit);

        public Task RemoveMountPointsAsync(long gameId, IReadOnlyList<string> ids) =>
            _inner.RemoveMountPointsAsync(gameId, ids);

        public Task<PlannedInstall?> PlanAsync(PlanRequest request) => _inner.PlanAsync(request);
    }

    [AvaloniaFact]
    public async Task AFileThatIsNoRecipeClosesTheWindow()
    {
        await StartAsync();
        var package = Package("Plain", Downloads).Path;

        var model = new ImportRecipeViewModel(
            ct => _services.GetRequiredService<RecipeImport>().OpenAsync(CycleRig.GameId, package, ct),
            package, fromDownload: true, Screen());
        await model.LoadAsync();

        Assert.Equal(ImportOutcome.NotARecipe, _outcome);
    }

    [AvaloniaFact]
    public async Task AMissingPluginIsOnlyOfferedToBeFound()
    {
        await StartAsync();
        var asked = new List<string>();
        var file = Path.Combine(_root, "shared.cmmrecipe");
        RecipeArchive.Write(file, Recipe() with
        {
            PluginData = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["Some.Plugin"] = new Dictionary<string, string> { ["order"] = "{}" },
            },
        });
        var model = new ImportRecipeViewModel(
            ct => _services.GetRequiredService<RecipeImport>().OpenAsync(CycleRig.GameId, file, ct),
            file, fromDownload: false,
            Screen() with { FindPlugin = id => { asked.Add(id); return Task.CompletedTask; } });
        await model.LoadAsync();

        var row = Assert.Single(model.Rows, r => r.Title == "Some.Plugin");
        Assert.Equal("Find", row.ActionText);
        row.Action!.Execute(null);

        Assert.Equal(["Some.Plugin"], asked);
    }

    private ImportRecipeViewModel Model(Recipe recipe, params RecipeAttachment[] files)
    {
        var file = Path.Combine(_root, "shared.cmmrecipe");
        RecipeArchive.Write(file, recipe, files);
        return new ImportRecipeViewModel(
            ct => _services.GetRequiredService<RecipeImport>().OpenAsync(CycleRig.GameId, file, ct),
            file, fromDownload: false, Screen());
    }

    private ImportScreen Screen() => new(
        _ => Task.FromResult(_folder), _ => { },
        profile => { _imported = profile; return Task.CompletedTask; },
        outcome => _outcome = outcome,
        (_, failure) => _failure = failure.Message);

    private static Recipe Recipe(params RecipeMod[] mods) =>
        new() { Game = new RecipeGame(null, "Game.exe"), Mods = mods };

    private (string Path, RecipePackageEntry Entry) Package(string name, string folder)
    {
        Directory.CreateDirectory(folder);
        var zip = Path.Combine(folder, name + ".zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry(name + ".txt").Open()))
            writer.Write(name);

        return (zip, new RecipePackageEntry
        {
            File = new RecipePackageFile(name + ".zip",
                Sha256: Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(zip)))),
            Result = [new FileMove(name + ".txt", name + ".txt")],
        });
    }

    private async Task StartAsync(Action<IServiceCollection>? replace = null)
    {
        _rig = new CycleRig(_root);
        await _rig.CreateGameAsync();
        _app = await App.StartAsync(_rig, composed: services => _services = services, replace: replace);

        Directory.CreateDirectory(Downloads);
        _app.GameConfig.DownloadsFolderPath = Downloads;
        _app.GameConfig.GameExecutablePath = Path.Combine(_rig.GamePath, "Game.exe");
        _app.GameConfig.SaveGame!();
        await _app.GameManager.SaveCurrentGameAsync();
    }

    private async Task<long> ImportAsync(Recipe recipe)
    {
        var file = Path.Combine(_root, "shared.cmmrecipe");
        RecipeArchive.Write(file, recipe);

        using var opened = await _services.GetRequiredService<RecipeImport>().OpenAsync(CycleRig.GameId, file);
        return await opened!.ImportAsync("Shared", new HashSet<int>(), new Dictionary<int, string>());
    }
}
