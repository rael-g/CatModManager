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
using CatModManager.Tests.Support;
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
        }

        Assert.True(_failures.Count == 0, string.Join(Environment.NewLine, _failures));
    }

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
