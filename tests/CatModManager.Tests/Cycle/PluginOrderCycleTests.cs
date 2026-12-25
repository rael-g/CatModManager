using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CmmPlugin.BethesdaTools;
using CmmPlugin.BethesdaTools.Services;
using CmmPlugin.BethesdaTools.Tabs;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>Each profile has its plugin order, through the application, the plugin and a real mount.</summary>
[Integration]
public sealed class PluginOrderCycleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-plugins-" + Path.GetRandomFileName());
    private readonly MemoryPluginSettings _settings = new();

    private CycleRig _rig = null!;
    private UiExtensionHost _host = null!;
    private MainWindowViewModel _app = null!;
    private PluginsTabViewModel _tab = null!;
    private SqlitePluginDataStore _data = null!;
    private AppSessionState _session = null!;

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string Prefix => Path.Combine(_root, "prefix");

    private string PluginsTxt => Path.Combine(
        Prefix, "drive_c", "users", "steamuser", "AppData", "Local", _folder, "Plugins.txt");

    private string _folder = "Skyrim Special Edition";

    private async Task SetUpAsync(string executable = "SkyrimSE.exe", params string[] plugins)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps plugins.txt in the user's own profile.");

        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        CycleRig.Write(Path.Combine(rig.GamePath, executable), "the game");
        Directory.CreateDirectory(Path.Combine(Prefix, "drive_c", "users", "steamuser"));

        var game = (await rig.Games.ListGamesAsync()).Single();
        game.GameExecutablePath = Path.Combine(rig.GamePath, executable);
        game.WinePrefixPath = Prefix;
        await rig.Games.SaveGameAsync(game);

        foreach (var plugin in plugins.Length > 0 ? plugins : ["a.esp", "b.esp", "c.esp"])
            CycleRig.Write(Path.Combine(rig.Mods, Path.GetFileNameWithoutExtension(plugin), plugin), plugin);
    }

    /// <summary>The application with the plugin, as opening it does.</summary>
    private async Task StartAsync(IGameLaunchService? launcher = null)
    {
        _host = new UiExtensionHost();
        _rig = new CycleRig(_root, hooks: _host.VfsHooks);
        _data = _rig.PluginData;

        _session = new AppSessionState();
        var context = Substitute.For<IPluginContext>();
        context.State.Returns(new ModManagerStateAdapter(_session));
        context.Ui.Returns(_host);
        context.Settings.Returns(_settings);
        context.ProfileData.Returns(_data.For("CmmPlugin.BethesdaTools"));
        context.Log.Returns(new SilentLogger());
        new BethesdaToolsPlugin().Initialize(context);
        _tab = _host.InspectorTabs.OfType<PluginsInspectorTab>().Single().ViewModel;

        _app = await App.StartAsync(_rig, _session, launcher: launcher);
    }

    private async Task EnableEveryModAsync()
    {
        foreach (var mod in _app.Library.AllMods.ToList()) mod.IsEnabled = true;
        await _app.ProfileManager.FinishSavesAsync();
        _tab.Refresh();
    }

    private long Open => _app.ProfileManager.CurrentProfile!.Id;

    private async Task SwitchAsync(long profile)
    {
        Assert.True(await _app.ProfileManager.SwitchToAsync(profile));
        await _app.ProfileManager.FinishSavesAsync();
    }

    private async Task<long> DuplicateAsync()
    {
        await _app.ProfileManager.DuplicateProfileCommand.ExecuteAsync(null);
        return Open;
    }

    private async Task MountAndUnmountAsync()
    {
        var mounted = await _app.Vfs.MountAsync();
        Assert.True(mounted.IsSuccess, mounted.ErrorMessage);
        Assert.True((await _app.Vfs.UnmountAsync()).IsSuccess);
    }

    private void Drag(string held, string onto)
    {
        _tab.MovePast(_tab.Entries.Single(e => e.FileName == held), _tab.Entries.Single(e => e.FileName == onto));
        _tab.SaveMoves();
    }

    private void Toggle(string plugin) =>
        _tab.Entries.Single(e => e.FileName == plugin).IsEnabled ^= true;

    private string Shown => string.Join(' ', _tab.Entries.Select(e => (e.IsEnabled ? "" : "-") + e.FileName[..^4]));

    private string File_ => string.Join(' ', File.ReadAllLines(PluginsTxt));

    private void Loot(params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PluginsTxt)!);
        File.WriteAllLines(PluginsTxt, lines);
    }

    [AvaloniaFact]
    public async Task TwoProfilesMountedInTurnKeepTheirOwnOrdersAndWhatChangedOutside()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        long first = Open;

        long second = await DuplicateAsync();
        Drag("c.esp", "a.esp");
        Assert.Equal("c a b", Shown);
        Assert.False(File.Exists(PluginsTxt));

        await SwitchAsync(first);
        Toggle("b.esp");
        Assert.Equal("*a.esp b.esp *c.esp", File_);
        await MountAndUnmountAsync();
        Assert.Equal("*a.esp b.esp *c.esp", File_);

        await SwitchAsync(second);
        await MountAndUnmountAsync();
        Assert.Equal("*c.esp *a.esp *b.esp", File_);

        Loot("*b.esp", "*c.esp", "a.esp");
        await SwitchAsync(first);
        Assert.Equal("a -b c", Shown);
        await MountAndUnmountAsync();
        Assert.Equal("*a.esp b.esp *c.esp", File_);

        await SwitchAsync(second);
        Assert.Equal("b c -a", Shown);
    }

    [AvaloniaFact]
    public async Task TheFirstTimeEveryProfileTakesTheOrderOfTheFileAndLaterOnesDoNot()
    {
        await SetUpAsync();
        await new CycleRig(_root).Profiles.SaveProfileAsync(new Profile { Name = "Other", GameId = CycleRig.GameId });
        Loot("*c.esp", "b.esp", "*a.esp");

        await StartAsync();
        await EnableEveryModAsync();
        long opened = Open;
        Assert.Equal("c -b a", Shown);
        await SwitchAsync(_app.ProfileManager.AvailableProfiles.Single(p => p.Id != opened).Id);
        await EnableEveryModAsync();
        Assert.Equal("c -b a", Shown);

        await _app.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        await EnableEveryModAsync();
        Assert.Equal("a b c", Shown);
        Assert.Equal("*c.esp b.esp *a.esp", File_);
    }

    [AvaloniaFact]
    public async Task APluginThatIsNotInstalledKeepsItsPlaceAndStateUntilItReturns()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        Toggle("b.esp");
        var mod = Path.Combine(_rig.Mods, "b");

        Directory.Move(mod, mod + ".away");
        _tab.Refresh();
        Assert.Equal("a c", Shown);
        Drag("c.esp", "a.esp");
        Assert.Equal("*c.esp *a.esp", File_);

        Directory.Move(mod + ".away", mod);
        _tab.Refresh();
        Assert.Equal("c -b a", Shown);
        await MountAndUnmountAsync();
        Assert.Equal("*c.esp b.esp *a.esp", File_);
    }

    [AvaloniaFact]
    public async Task AnEmptiedFileChangesNoOrder()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        Drag("c.esp", "a.esp");

        Loot();
        await MountAndUnmountAsync();

        Assert.Equal("*c.esp *a.esp *b.esp", File_);
    }

    [AvaloniaFact]
    public async Task WhereTheFileListsOnlyEnabledPluginsOneTakenOutIsDisabled()
    {
        _folder = "Skyrim";
        await SetUpAsync("TESV.exe");
        await StartAsync();
        await EnableEveryModAsync();
        Drag("c.esp", "a.esp");
        Toggle("a.esp");
        Assert.Equal("c.esp b.esp", File_);

        Loot("b.esp");
        CycleRig.Write(Path.Combine(_rig.Mods, "b", "new.esp"), "new");
        await MountAndUnmountAsync();

        Assert.Equal("b.esp new.esp", File_);
        _tab.Refresh();
        Assert.Equal("-c -a b new", Shown);
    }

    [AvaloniaFact]
    public async Task OpenedWithAMountStandingTheNextMountWritesItsOwnProfile()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        long first = Open;
        long second = await DuplicateAsync();
        Drag("c.esp", "a.esp");
        await SwitchAsync(first);
        Assert.True((await _app.Vfs.MountAsync()).IsSuccess);

        await StartAsync();
        await SwitchAsync(second);
        await MountAndUnmountAsync();

        Assert.Equal("*c.esp *a.esp *b.esp", File_);
    }

    [AvaloniaFact]
    public async Task AMountThatFailsLeavesTheFileWithItsNewOwner()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        long first = Open;
        long second = await DuplicateAsync();
        Drag("c.esp", "a.esp");
        _host.RegisterVfsLifecycleHook(new Fails());

        Assert.False((await _app.Vfs.MountAsync()).IsSuccess);
        Assert.Equal("*c.esp *a.esp *b.esp", File_);
        Loot("*b.esp", "*a.esp", "*c.esp");
        _tab.Refresh();

        Assert.Equal("b a c", Shown);
        await SwitchAsync(first);
        Assert.Equal("a b c", Shown);
    }

    [AvaloniaFact]
    public async Task AFileThatCannotBeWrittenKeepsItsOwnerAndTheMountGoesOn()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        long first = Open;
        await DuplicateAsync();
        var owned = _settings.Stored["plugins-txt"];
        Directory.CreateDirectory(PluginsTxt);

        await MountAndUnmountAsync();

        Assert.Equal(owned, _settings.Stored["plugins-txt"]);
        Assert.Contains($"\"ProfileId\":{first}", owned);
    }

    [AvaloniaFact]
    public async Task ADeletedProfileTakesItsOrderWithIt()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        long copy = await DuplicateAsync();
        Assert.NotEmpty(_data.AllOf(copy));

        await _app.ProfileManager.DeleteProfileCommand.ExecuteAsync(null);

        Assert.Empty(_data.AllOf(copy));
    }

    [AvaloniaFact]
    public async Task NothingIsWrittenForAGameThatIsNotABethesdaOne()
    {
        await SetUpAsync("Game.exe");
        await StartAsync();
        await EnableEveryModAsync();

        await MountAndUnmountAsync();

        Assert.False(File.Exists(PluginsTxt));
        Assert.Empty(_data.AllOf(Open));
        Assert.Empty(_settings.Stored);
    }

    private void PutByHand(params string[] plugins)
    {
        foreach (var plugin in plugins) CycleRig.Write(Path.Combine(_root, "game", "Data", plugin), plugin);
    }

    [AvaloniaFact]
    public async Task APluginNoModProvidesStaysInTheFileAsItWas()
    {
        await SetUpAsync();
        PutByHand("cc.esm", "hand.esp", "unlisted.esp");
        Loot("*cc.esm", "*a.esp", "hand.esp", "*gone.esp", "*b.esp", "*c.esp");
        await StartAsync();
        await EnableEveryModAsync();
        long first = Open;
        Assert.Equal("a b c", Shown);

        await MountAndUnmountAsync();
        Assert.Equal("*cc.esm *a.esp hand.esp *b.esp *c.esp", File_);

        await DuplicateAsync();
        Drag("c.esp", "a.esp");
        await MountAndUnmountAsync();
        Assert.Equal("*cc.esm *c.esp *a.esp hand.esp *b.esp", File_);

        await _app.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        await EnableEveryModAsync();
        await MountAndUnmountAsync();
        Assert.Equal("*cc.esm *a.esp hand.esp *b.esp *c.esp", File_);

        Toggle("b.esp");
        Assert.Equal("*cc.esm *a.esp hand.esp b.esp *c.esp", File_);

        await SwitchAsync(first);
        Assert.Equal("a b c", Shown);
    }

    [AvaloniaFact]
    public async Task APluginNoModProvidesStaysInAFileOfEnabledPluginsOnly()
    {
        _folder = "Skyrim";
        await SetUpAsync("TESV.exe");
        PutByHand("cc.esm", "hand.esp", "unlisted.esp");
        Loot("cc.esm", "a.esp", "hand.esp", "gone.esp", "b.esp", "c.esp");
        await StartAsync();
        await EnableEveryModAsync();

        await MountAndUnmountAsync();
        Assert.Equal("cc.esm a.esp hand.esp b.esp c.esp", File_);

        await DuplicateAsync();
        Drag("c.esp", "a.esp");
        Toggle("a.esp");
        await MountAndUnmountAsync();
        Assert.Equal("cc.esm c.esp hand.esp b.esp", File_);

        await _app.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        await EnableEveryModAsync();
        await MountAndUnmountAsync();
        Toggle("b.esp");
        Assert.DoesNotContain("b.esp", File_);
        Assert.Contains("hand.esp", File_);
        Assert.DoesNotContain("unlisted.esp", File_);
    }

    [AvaloniaFact]
    public async Task AFileThatCannotBeWrittenIsSaidAfterTheMount()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        Directory.CreateDirectory(PluginsTxt);

        Assert.True((await _app.Vfs.MountAsync()).IsSuccess);

        Assert.StartsWith("Mounted. plugins.txt was not written", _app.Vfs.StatusMessage);
        Assert.True((await _app.Vfs.UnmountAsync()).IsSuccess);
    }

    [AvaloniaFact]
    public async Task DuplicatingTakesWhatChangedInTheFileSinceItWasLastRead()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        Drag("b.esp", "a.esp");

        Loot("*c.esp", "*a.esp", "*b.esp");
        await DuplicateAsync();

        Assert.Equal("c a b", Shown);
    }

    [AvaloniaFact]
    public async Task LaunchingKeepsSayingThatTheFileWasNotWritten()
    {
        await SetUpAsync();
        var whilePlaying = "";
        var launcher = Substitute.For<IGameLaunchService>();
        await StartAsync(launcher);
        launcher.LaunchGameAsync(default, default, default, default!).ReturnsForAnyArgs(_ =>
        {
            whilePlaying = _app.StatusMessage;
            return Task.FromResult(OperationResult<bool>.Success(true));
        });
        await EnableEveryModAsync();
        Directory.CreateDirectory(PluginsTxt);

        await _app.LaunchGameCommand.ExecuteAsync(null);

        Assert.StartsWith("Launching game... plugins.txt was not written", whilePlaying);
        Assert.StartsWith("Game closed \u2014 unmounted. plugins.txt was not written", _app.StatusMessage);
    }

    [AvaloniaFact]
    public async Task AFileThatAppearsBeforeTheFirstMountGivesItsOrder()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();

        Loot("*c.esp", "a.esp", "*b.esp");
        await MountAndUnmountAsync();

        Assert.Equal("*c.esp a.esp *b.esp", File_);
    }

    [AvaloniaFact]
    public async Task AChangeThatCannotBeWrittenChangesNothing()
    {
        await SetUpAsync();
        await StartAsync();
        await EnableEveryModAsync();
        var stored = _data.AllOf(Open)["CmmPlugin.BethesdaTools"]["order"];
        Directory.CreateDirectory(PluginsTxt);

        Toggle("b.esp");

        Assert.Equal("a b c", Shown);
        Assert.Equal(stored, _data.AllOf(Open)["CmmPlugin.BethesdaTools"]["order"]);
        Assert.Contains("could not be written", _tab.Status);
    }

    [AvaloniaFact]
    public async Task APrefixThatIsNotThereWritesNothingAndWarnsOfNothing()
    {
        await SetUpAsync();
        Directory.Delete(Path.Combine(Prefix, "drive_c"), true);
        await StartAsync();
        await EnableEveryModAsync();

        Assert.True((await _app.Vfs.MountAsync()).IsSuccess);

        Assert.Equal("Mounted.", _app.Vfs.StatusMessage);
        Assert.False(Directory.Exists(Path.Combine(Prefix, "drive_c")));
        Assert.Empty(_data.AllOf(Open));
        Assert.DoesNotContain("plugins-txt", _settings.Stored.Keys);
        Assert.True((await _app.Vfs.UnmountAsync()).IsSuccess);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecipeNamesNoPluginOfADisabledOrARemovedMod(bool mounted)
    {
        await SetUpAsync("SkyrimSE.exe", "kept.esp", "sleeper.esp", "gone.esp", "loose.esp");
        await StartAsync();
        await EnableEveryModAsync();
        Drag("loose.esp", "kept.esp");
        await MountAndUnmountAsync();
        await RemoveAsync("loose");
        PutByHand("loose.esp");
        if (mounted) Assert.True((await _app.Vfs.MountAsync()).IsSuccess);
        var sleeper = _app.Library.AllMods.Single(m => m.Name == "sleeper");
        sleeper.IsEnabled = false;
        await RemoveAsync("gone");
        Assert.Equal(mounted, File.Exists(Path.Combine(_rig.GamePath, "Data", "gone.esp")));
        var stored = _data.AllOf(Open)["CmmPlugin.BethesdaTools"]["order"];
        Assert.All(["gone", "loose", "kept", "sleeper"], name => Assert.Contains(name + ".esp", stored));

        var saved = await ExportAsync();

        Assert.Equal(["loose.esp", "kept.esp"], OrderIn(saved));
        using (var zip = ZipFile.OpenRead(saved))
        using (var reader = new StreamReader(zip.GetEntry("recipe.json")!.Open()))
        {
            var json = reader.ReadToEnd();
            Assert.DoesNotContain("sleeper", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("gone.esp", json, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(stored, _data.AllOf(Open)["CmmPlugin.BethesdaTools"]["order"]);
        if (mounted) Assert.True((await _app.Vfs.UnmountAsync()).IsSuccess);
    }

    [AvaloniaFact]
    public async Task AfterAMountOfAnEarlierSessionIsTakenDownWhatIsLooseInDataIsReadAsItIs()
    {
        await SetUpAsync("SkyrimSE.exe", "kept.esp", "loose.esp");
        await StartAsync();
        await EnableEveryModAsync();
        Assert.True((await _app.Vfs.MountAsync()).IsSuccess);
        await StartAsync();
        Assert.True((await _app.Vfs.UnmountAsync()).IsSuccess);
        await RemoveAsync("loose");
        PutByHand("loose.esp");

        Assert.Equal(["kept.esp", "loose.esp"], OrderIn(await ExportAsync()));
        Assert.DoesNotContain("kept.esp", _settings.Stored.GetValueOrDefault("loose-before-mount", ""));
    }

    [AvaloniaFact]
    public async Task AMountOfAnEarlierSessionStillHidesWhatARemovedModLeftDeployed()
    {
        await SetUpAsync("SkyrimSE.exe", "kept.esp", "gone.esp");
        await StartAsync();
        await EnableEveryModAsync();
        Assert.True((await _app.Vfs.MountAsync()).IsSuccess);
        await StartAsync();
        await RemoveAsync("gone");

        Assert.Equal(["kept.esp"], OrderIn(await ExportAsync()));
        Assert.True((await _app.Vfs.UnmountAsync()).IsSuccess);
    }

    [AvaloniaFact]
    public async Task WhileAnotherProfileIsMountedWhatARemovedModLeftDeployedIsStillHidden()
    {
        await SetUpAsync("SkyrimSE.exe", "kept.esp", "gone.esp");
        await StartAsync();
        await EnableEveryModAsync();
        Assert.True((await _app.Vfs.MountAsync()).IsSuccess);
        await DuplicateAsync();
        await RemoveAsync("gone");

        Assert.Equal(["kept.esp"], OrderIn(await ExportAsync()));
        Assert.True((await _app.Vfs.UnmountAsync()).IsSuccess);
    }

    private async Task<string> ExportAsync()
    {
        var saved = Path.Combine(_root, "profile.cmmrecipe");
        var installs = new SqliteInstallDataStore(new AppDatabase(new TempPathService(_rig.AppData)));
        var draft = await new RecipeExporter(installs, _data, () => [], _rig.Log)
            .ExamineAsync(_session.ReadProfileSnapshot!()!, default);
        await draft.SaveAsync(saved, [], default);
        return saved;
    }

    private static IEnumerable<string> OrderIn(string saved) =>
        JsonSerializer.Deserialize<PluginOrders.StoredOrder>(
            RecipeArchive.Read(saved, new RecipeLimits(long.MaxValue)).Recipe.PluginData["CmmPlugin.BethesdaTools"]["order"])!
            .Plugins.Select(p => p.Name);

    private async Task RemoveAsync(string mod)
    {
        Assert.True(await _app.RemoveModsAsync([_app.Library.AllMods.Single(m => m.Name == mod)]));
        await _app.ProfileManager.FinishSavesAsync();
        _tab.Refresh();
    }

    private sealed class Fails : IVfsLifecycleHook
    {
        public Task OnBeforeMountAsync(MountInfo info) => throw new IOException("no");
        public Task OnAfterUnmountAsync(string mountPath) => Task.CompletedTask;
    }
}
