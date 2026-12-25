using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using CmmPlugin.BethesdaTools.Services;
using CmmPlugin.BethesdaTools.Tabs;
using CatModManager.Core.Imports;
using CatModManager.Ui.Plugins;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SkiaSharp;
using Xunit;

namespace CatModManager.Tests.Pictures;

[Integration]
[Visual]
public class ScreenPicturesTests
{
    private const int ChannelTolerance = 8;
    private const double DifferingPixelsAllowed = 0.0005;

    private readonly List<string> _failures = [];

    /// <summary>Lets <c>eng/app.sh</c> start the application over the same content.</summary>
    [Fact(Explicit = true)]
    public async Task SeedsTheContent()
    {
        var root = Environment.GetEnvironmentVariable("CMM_SEED_ROOT");
        if (root != null) await ScreenFixture.SeedAsync(root);
    }

    [AvaloniaFact]
    public async Task TheScreensLookAsTheyDid()
    {
        await using (var empty = await ScreenSession.OpenAsync(withContent: false))
        {
            empty.SelectTab("WorkspaceTabControl", "MODS");
            await CompareAsync("main-no-game", empty.Window);
        }

        await using (var session = await ScreenSession.OpenAsync(withContent: true))
        {
            await ScreenSession.ShowsAsync(session.Window, ScreenFixture.SelectedMod);

            session.SelectTab("WorkspaceTabControl", "MODS");
            await CompareAsync("main-mods", session.Window);

            session.SelectTab("WorkspaceTabControl", "OVERRIDES");
            await ScreenSession.ShowsAsync(session.Window, "Open");
            await CompareAsync("main-overrides", session.Window);

            session.SelectTab("WorkspaceTabControl", "DOWNLOADS");
            await CompareAsync("downloads-empty", session.Window);

            ShowDownloads(session, EveryState());
            await ScreenSession.ShowsAsync(session.Window, "Interrupted");
            await CompareAsync("downloads-states", session.Window);

            ShowDownloads(session, ABatchWaitingForAClick());
            await ScreenSession.ShowsAsync(session.Window, "Waiting for your click");
            await CompareAsync("downloads-batch", session.Window);

            ShowDownloads(session, AnImportHalfDone());
            await ScreenSession.ShowsAsync(session.Window, "Waiting for your file");
            await CompareAsync("downloads-import", session.Window);

            session.SelectTab("WorkspaceTabControl", "MODS");
            await session.SelectModAsync(ScreenFixture.SelectedMod);

            session.SelectTab("InspectorTabControl", "INFO");
            await ScreenSession.ShowsAsync(session.Window, "Essential");
            await CompareAsync("inspector-info", session.Window);

            session.SelectTab("InspectorTabControl", "FILES");
            await ExpandFilesAsync(session, "water.dds");
            await CompareAsync("inspector-files", session.Window);

            session.SelectTab("InspectorTabControl", "TOOLS");
            await ScreenSession.ShowsAsync(session.Window, "Save Cleaner");
            await CompareAsync("inspector-tools", session.Window);

            session.SelectTab("InspectorTabControl", "LOG");
            await FixLogAsync(session);
            await CompareAsync("inspector-log", session.Window);

            var settings = await session.OpenDialogAsync("Game", "Edit Game…");
            await ScreenSession.ShowsAsync(settings, "MOUNT POINTS");
            await CompareAsync("game-settings", settings);
            settings.Close();
            await ScreenSession.UntilAsync(() => session.Window.OwnedWindows.Count == 0, "the dialog is closed");

            var installer = App.Services!.GetRequiredService<MainWindowViewModel>().Installer;
            var answer = installer.AskSameName!(
                new SameNameQuestion("Better Water", "2.1", "Better Water-1042-2-2-1735000000.7z"));
            await CompareQuestionAsync("same-name-question", session);
            Assert.Equal(SameNameAnswer.Cancel, await answer);

            var confirmed = installer.ConfirmJoinedUpdate!(new JoinedUpdateQuestion("Better Water",
                ["Better Water - 4K Textures-1043-1-0.7z", "Water Patch for Weathers-1101-1-2.zip"]));
            await CompareQuestionAsync("joined-update-question", session);
            Assert.False(await confirmed);
        }

        Assert.True(_failures.Count == 0, string.Join(Environment.NewLine, _failures));
    }

    private async Task CompareQuestionAsync(string name, ScreenSession session)
    {
        await ScreenSession.UntilAsync(() => session.Window.OwnedWindows.Count == 1, "the question is asked");
        var question = session.Window.OwnedWindows[0];
        await ScreenSession.ShowsAsync(question, "Update");
        await CompareAsync(name, question);
        question.Close();
        await ScreenSession.UntilAsync(() => session.Window.OwnedWindows.Count == 0, "the question is closed");
    }

    [AvaloniaFact]
    public async Task TheRemoveModConfirmationLooksAsItDid()
    {
        await using var session = await ScreenSession.OpenAsync(withContent: true);
        await ScreenSession.ShowsAsync(session.Window, ScreenFixture.SelectedMod);
        var profiles = App.Services!.GetRequiredService<IProfileService>();
        var vm = App.Services!.GetRequiredService<MainWindowViewModel>();
        var mod = vm.Library.AllMods.Single(m => m.Name == ScreenFixture.SelectedMod);
        foreach (var name in new[] { "Survival", "Test" })
            await profiles.SaveProfileAsync(new Profile
            {
                Name = name,
                GameId = OpenGameId(),
                Mods = [new CatModManager.Core.Models.Mod(mod.Name, mod.ModRootPath, 0) { IsEnabled = true }],
            });

        var removing = App.Services!.GetRequiredService<IModManagerState>().RemoveModsAsync([mod]);
        await ScreenSession.UntilAsync(() => session.Window.OwnedWindows.Count == 1, "the dialog is open");
        var dialog = session.Window.OwnedWindows[0];
        await CompareAsync("remove-mod", dialog);
        dialog.Close();

        Assert.False(await removing);
        Assert.True(_failures.Count == 0, string.Join(Environment.NewLine, _failures));
    }

    [AvaloniaFact]
    public async Task TheImportWindowLooksAsItDid()
    {
        await using var session = await ScreenSession.OpenAsync(withContent: true);
        await ScreenSession.ShowsAsync(session.Window, ScreenFixture.SelectedMod);
        var source = Substitute.For<IDownloadSource>();
        source.Id.Returns(ImportPicture.Source);
        App.Services!.GetRequiredService<UiExtensionHost>().RegisterDownloadSource(source);
        var shell = App.Services!.GetRequiredService<MainWindowViewModel>();
        var import = App.Services!.GetRequiredService<RecipeImport>();
        var file = ImportPicture.Write();

        foreach (var (name, height) in new[] { ("import-recipe", 660), ("import-recipe-tall", 1500) })
        {
            var window = new ImportRecipeWindow(shell, import, file, fromDownload: true) { Height = height };
            window.Show();
            await ScreenSession.ShowsAsync(window, "Data: tool.exe");
            await CompareAsync(name, window);
            window.Close();
        }

        Assert.True(_failures.Count == 0, string.Join(Environment.NewLine, _failures));
    }

    [AvaloniaFact]
    public async Task TheExportWindowLooksAsItDid()
    {
        await PictureExportAsync("export-recipe", EverythingToSay(), lines => lines > 0);
        await PictureExportAsync("export-recipe-complete", AllComplete(), lines => lines > 0);
        Assert.True(_failures.Count == 0, string.Join(Environment.NewLine, _failures));
    }

    private async Task PictureExportAsync(string name, ExportReport report, Func<int, bool> shown)
    {
        var draft = Substitute.For<IExportDraft>();
        draft.Report.Returns(report);
        var export = Substitute.For<IRecipeExport>();
        export.ExamineAsync(default).ReturnsForAnyArgs(Task.FromResult(draft));

        var window = new ExportRecipeWindow(export) { Height = name.EndsWith("complete") ? 420 : 1100 };
        window.Show();
        await ScreenSession.UntilAsync(
            () => shown(((ExportRecipeViewModel)window.DataContext!).Rows.Count), "the report is shown");
        await CompareAsync(name, window);
        window.Close();
    }

    private static ExportReport EverythingToSay()
    {
        var unchanged = new FileChanges([], [], []);
        ExportedMod Of(string name, ExportState state, FileChanges? changes) => new(name, "1.2", state, changes);

        return new ExportReport("Survival",
            [
                Of("Water Patch for Weathers", ExportState.Complete, unchanged),
                Of("Hand Made Tweaks", ExportState.Neither, null),
                Of("Better Water", ExportState.NoResult, unchanged),
                Of("Old Textures With a Very Long Name That Has To Wrap Onto a Second Line Of The Window",
                   ExportState.NoOrigin, unchanged),
                Of("Essential Fixes", ExportState.Complete, new FileChanges(
                    ["SKSE/Plugins/essential.ini"], ["meshes/door.nif"], ["textures/landscape/snow/snow01_n.dds"])),
                .. Enumerable.Range(1, 40).Select(i => Of($"Complete Mod {i}", ExportState.Complete, unchanged)),
            ],
            NotInstalled: ["Broken Archive"],
            Waiting: ["Lanterns of the North"],
            Overrides:
            [
                new ExportFolder("one", "[overwrite] Survival \u2014 data", "Data", 12, 3_400_000, []),
                new ExportFolder("two", "[overwrite] Survival \u2014 root", "Game folder", 1, 812,
                    ["the override 'logs/session.log'"]),
            ],
            Withheld: ["the installer choices of 'Better Water'"],
            Unrecognised: 3);
    }

    private static ExportReport AllComplete() => new("Default",
        Enumerable.Range(1, 300)
            .Select(i => new ExportedMod($"Mod {i}", "1.0", ExportState.Complete, new FileChanges([], [], [])))
            .ToList(),
        [], [], [], [], 0);

    [AvaloniaFact]
    public async Task ThePluginsTabLooksAsItDid()
    {
        var files = Substitute.For<IFileService>();
        files.FileExists(Path.Combine("game", "SkyrimSE.exe")).Returns(true);
        files.DirectoryExists("mod").Returns(true);
        files.GetFiles("mod", "*").Returns(
            [.. new[] { "Unofficial Patch.esm", "Better Cities.esp", "Water.esp", "Lights.esl" }
                .Select(n => Path.Combine("mod", n))]);
        var state = Substitute.For<IModManagerState>();
        state.DataFolderPath.Returns("game");
        state.GameExecutablePath.Returns(Path.Combine("game", "SkyrimSE.exe"));
        state.WinePrefixPath.Returns("prefix");
        var mod = Mod("mod");
        state.ActiveMods.Returns([mod]);
        state.Profiles.Returns([new GameProfile(1, "Default", true)]);
        files.DirectoryExists(Path.Combine("prefix", "drive_c", "users")).Returns(true);
        files.GetDirectories(Path.Combine("prefix", "drive_c", "users"))
            .Returns([Path.Combine("prefix", "drive_c", "users", "steamuser")]);
        var log = new SilentLogger();
        var orders = new PluginOrders(new LoadOrderService(log, files), new BethesdaDetector(files),
            new GamePathResolver(files, log), new NoProfileData(), new MemoryPluginSettings(), state);
        var tab = new PluginsTabViewModel(orders, state);
        var window = new Window { Width = 420, Height = 320, Content = new PluginsTabControl(tab) };
        window.Show();

        await CompareAsync("plugins-tab", window);

        window.Close();
        Assert.True(_failures.Count == 0, string.Join(Environment.NewLine, _failures));
    }

    private static IModInfo Mod(string folder)
    {
        var mod = Substitute.For<IModInfo>();
        mod.ModRootPath.Returns(folder);
        mod.IsEnabled.Returns(true);
        return mod;
    }

    private sealed class NoProfileData : IPluginProfileData
    {
        public T Get<T>(long profileId, string key) where T : class, new() => new();
        public void Set<T>(long profileId, string key, T value) where T : class { }
        public event Action<long>? Gathering { add { } remove { } }
        public void ForRecipes(RecipeValueFilter filter) { }
    }

    /// <summary>
    /// Puts a list made by hand behind the screen: the real service would open pages in a browser.
    /// </summary>
    private static void ShowDownloads(ScreenSession session, FakeDownloads downloads)
    {
        var tab = session.Find<TabControl>("WorkspaceTabControl").Items.OfType<TabItem>()
            .Single(t => t.Header as string == "DOWNLOADS");
        var state = App.Services!.GetRequiredService<IModManagerState>();
        var source = Substitute.For<IDownloadSource>();
        source.Id.Returns("picture");
        source.DisplayName.Returns("Picture Source");
        source.CreateStatusView().Returns(new TextBlock { Text = "Picture Source: signed in", Margin = new(16, 10) });
        downloads.SourceList.Add(source);

        tab.Content = new DownloadsView
        {
            DataContext = new DownloadsViewModel(state, downloads, Substitute.For<IPluginLogger>())
        };
    }

    private static long OpenGameId() =>
        App.Services!.GetRequiredService<IModManagerState>().Games.Single(g => g.IsOpen).Id;

    private static FakeDownloads EveryState()
    {
        var game = OpenGameId();
        var downloads = new FakeDownloads();
        downloads.Add(1, DownloadState.Completed, game, name: "Finished Textures");
        downloads.Add(2, DownloadState.Failed, game, name: "Broken Meshes",
            message: "The server sent nothing for 60 seconds.");
        downloads.Add(3, DownloadState.Cancelled, game, name: "Unwanted Sounds");
        downloads.Add(4, DownloadState.Interrupted, game, name: "Half Way Patch");
        downloads.Add(5, DownloadState.Running, game, progress: 42, name: "Big Overhaul");
        downloads.Add(6, DownloadState.WaitingForUser, game, message: "https://example.invalid/6",
            name: "Clicked For Armour");
        downloads.Add(7, DownloadState.Queued, game, name: "Next Weapons");
        return downloads;
    }

    private static FakeDownloads ABatchWaitingForAClick()
    {
        var game = OpenGameId();
        var downloads = new FakeDownloads();
        downloads.Add(1, DownloadState.WaitingForUser, game, message: "https://example.invalid/1", name: "First Mod");
        for (var id = 2; id <= 12; id++) downloads.Add(id, DownloadState.Queued, game);
        return downloads;
    }

    private static FakeDownloads AnImportHalfDone()
    {
        var game = OpenGameId();
        var downloads = new FakeDownloads();

        void Add(long id, DownloadState state, string name, string? message = null, string source = "picture",
            string? page = null, double progress = 0, ImportHold hold = ImportHold.None) =>
            downloads.Change(downloads.Add(id, state, game, progress, message, name) with
            {
                ForImport = true, Source = source, Page = page, Hold = hold,
            });

        Add(1, DownloadState.WaitingForUser, "Lanterns of the North",
            "Download \"Main file, no plugin\" from the author's page.", source: "",
            page: "https://example.invalid/lanterns");
        Add(2, DownloadState.Completed, "Survival Core", "Needs your answer to install.", hold: ImportHold.Answer);
        Add(3, DownloadState.Completed, "Water Overhaul",
            "Waits for the other packages of the mod.", hold: ImportHold.OtherPackages);
        Add(4, DownloadState.Running, "Snow Textures", progress: 63);
        Add(5, DownloadState.WaitingForUser, "Stone Retexture", "https://example.invalid/5");
        Add(6, DownloadState.Failed, "Old Sounds", "The server sent nothing for 60 seconds.");
        return downloads;
    }

    private static App App => (App)Avalonia.Application.Current!;

    private static Task ExpandFilesAsync(ScreenSession session, string leaf) =>
        ScreenSession.UntilAsync(() =>
        {
            foreach (var node in session.Window.GetVisualDescendants().OfType<TreeViewItem>())
                node.IsExpanded = true;
            return ScreenSession.Texts(session.Window).Contains(leaf);
        }, $"the tree shows '{leaf}'");

    /// <summary>The real lines carry the time of day, so fixed ones take their place.</summary>
    private static async Task FixLogAsync(ScreenSession session)
    {
        const string failure = "[12:00:01] ERROR: A line reporting a failure.";

        var lines = (IList)session.Find<ListBox>("LogList").ItemsSource!;
        var type = lines.GetType().GetGenericArguments()[0];

        lines.Clear();
        lines.Add(LogLine(type, "[12:00:00] Profile 'Default' loaded.", isError: false));
        lines.Add(LogLine(type, failure, isError: true));
        await ScreenSession.ShowsAsync(session.Window, failure);
    }

    private static object LogLine(Type type, string text, bool isError)
    {
        var constructor = type.GetConstructors().Single(c => c.GetParameters().Length == 2);
        var arguments = constructor.GetParameters().Select(p =>
            p.ParameterType == typeof(string) ? text :
            p.ParameterType.IsEnum ? Enum.ToObject(p.ParameterType, isError ? 1 : 0) :
            (object)isError);

        return constructor.Invoke(arguments.ToArray());
    }

    private async Task CompareAsync(string name, Window window)
    {
        using var frame = await ScreenSession.FrameAsync(window);
        using var png = new MemoryStream();
        frame.Save(png);

        string project = ProjectRoot();
        string reference = Path.Combine(project, "Visual", "references", name + ".png");

        if (Environment.GetEnvironmentVariable("CMM_VISUAL_UPDATE") == "1")
        {
            File.WriteAllBytes(reference, png.ToArray());
            return;
        }

        using var actual = SKBitmap.Decode(png.ToArray());
        using var expected = File.Exists(reference) ? SKBitmap.Decode(reference) : null;

        string? problem = null;
        SKBitmap? difference = null;
        if (expected == null)
            problem = "has no reference";
        else if (expected.Width != actual.Width || expected.Height != actual.Height)
            problem = $"is {actual.Width}x{actual.Height}, the reference {expected.Width}x{expected.Height}";
        else
        {
            (int differing, difference) = Differences(expected, actual);
            if (differing > DifferingPixelsAllowed * actual.Width * actual.Height)
                problem = $"differs in {differing} pixels";
        }

        using (difference)
        {
            if (problem == null) return;

            string output = Path.Combine(project, "..", "..", "artifacts", "visual");
            Directory.CreateDirectory(output);
            string picture = Path.GetFullPath(Path.Combine(output, name + ".png"));
            File.WriteAllBytes(picture, png.ToArray());
            var written = picture;

            if (difference != null)
            {
                string marked = Path.GetFullPath(Path.Combine(output, name + ".diff.png"));
                using var encoded = difference.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(marked, encoded.ToArray());
                written += " and " + marked;
            }

            _failures.Add($"'{name}' {problem}: see {written}");
        }
    }

    private static (int Count, SKBitmap Marked) Differences(SKBitmap expected, SKBitmap actual)
    {
        var before = expected.Pixels;
        var after = actual.Pixels;
        var marked = new SKColor[after.Length];
        int count = 0;

        for (int i = 0; i < after.Length; i++)
        {
            SKColor a = before[i], b = after[i];
            bool differs = Math.Abs(a.Red - b.Red) > ChannelTolerance
                        || Math.Abs(a.Green - b.Green) > ChannelTolerance
                        || Math.Abs(a.Blue - b.Blue) > ChannelTolerance
                        || Math.Abs(a.Alpha - b.Alpha) > ChannelTolerance;
            if (differs) count++;
            marked[i] = differs ? SKColors.Magenta : new SKColor((byte)(b.Red / 3), (byte)(b.Green / 3), (byte)(b.Blue / 3));
        }

        return (count, new SKBitmap(actual.Width, actual.Height) { Pixels = marked });
    }

    private static string ProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CatModManager.Tests.csproj")))
            dir = dir.Parent;

        return dir?.FullName ?? throw new InvalidOperationException("Could not find the test project root");
    }
}
