using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

/// <summary>
/// The two dialogs the decision memory is worked through. Both are opened by a path nobody walks on
/// every change — one only when something new turns up in the game folder, the other only from
/// inside that one.
/// </summary>
public class OverwriteDialogLoadTests : IDisposable
{
    private readonly string              _dir;
    private readonly IFileDecisionMemory _memory;
    private readonly long                _game;

    public OverwriteDialogLoadTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_DecisionUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);

        var db  = new AppDatabase(new MockCatPathService(_dir));
        _memory = new SqliteFileDecisionMemory(db);
        _game   = new SqliteGameService(db).SaveGameAsync(new Game
        {
            DisplayName        = "Skyrim",
            BaseDataPath       = "/games/skyrim",
            GameExecutablePath = "/games/skyrim/game.exe",
        }).GetAwaiter().GetResult();
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private OverwriteReviewRequest Request(int rewritten = 0) => new(
        [new AppearedFile("d3d11.log", 412), new AppearedFile(Path.Combine("enbcache", "a.bin"), 4_000_000)],
        "/games/skyrim", _game, _memory, rewritten);

    [AvaloniaFact]
    public void TheReviewSaysWhatAppearedAndThatNothingHappenedToIt()
    {
        var dialog = new OverwriteReviewDialog(Request());

        var summary = dialog.FindControl<TextBlock>("SummaryText")!.Text!;
        Assert.Contains("2 file(s)", summary);
        Assert.Contains("/games/skyrim", summary);
        Assert.Contains("Nothing has been moved or deleted", summary);
    }

    /// <summary>
    /// A warning that is always there is one the user stops reading. This one is evidence: it shows
    /// up only when the session actually saw a game file rewritten from outside.
    /// </summary>
    [AvaloniaFact]
    public void TheUpdateWarningIsOnlyThereWhenSomethingWasSeen()
    {
        Assert.False(new OverwriteReviewDialog(Request()).FindControl<Border>("RewriteWarning")!.IsVisible);

        var warned = new OverwriteReviewDialog(Request(rewritten: 3));
        Assert.True(warned.FindControl<Border>("RewriteWarning")!.IsVisible);
        Assert.Contains("3 file(s)", warned.FindControl<TextBlock>("RewriteWarningText")!.Text!);
    }

    [AvaloniaFact]
    public void TheTreeIsRootedAtWhatAppearedRatherThanAtTheGameFolder()
    {
        var dialog = new OverwriteReviewDialog(Request());

        var roots = dialog.FindControl<TreeView>("FileTree")!.ItemsSource!.Cast<AppearedFileNode>().ToList();
        Assert.Equal(["enbcache", "d3d11.log"], roots.Select(n => n.Name));
    }

    [AvaloniaFact]
    public async Task ClosingTheReviewWritesTheAnswersDown()
    {
        var dialog = new OverwriteReviewDialog(Request());
        var roots  = dialog.FindControl<TreeView>("FileTree")!.ItemsSource!.Cast<AppearedFileNode>().ToList();

        roots.Single(n => n.Name == "d3d11.log").Disposition = FileDisposition.Discard;
        await dialog.RecordAsync();

        var set = await _memory.LoadAsync(_game);
        Assert.Equal(FileDisposition.Discard, set.For("d3d11.log"));
        Assert.Null(set.For("enbcache/a.bin"));
    }

    [AvaloniaFact]
    public async Task TheManagerListsWhatWasRememberedAndChangesIt()
    {
        await _memory.RememberAsync(_game, "d3d11.log", FileDisposition.Discard);

        var dialog = new DecisionManagerDialog(_game, _memory);
        await dialog.LoadAsync();

        var rows = dialog.FindControl<ItemsControl>("Rows")!.ItemsSource!.Cast<DecisionRow>().ToList();
        var row  = Assert.Single(rows);
        Assert.Contains("d3d11.log", row.Scope);

        row.Disposition = FileDisposition.Ignore;
        await dialog.LastWrite;

        Assert.Equal(FileDisposition.Ignore, (await _memory.LoadAsync(_game)).For("d3d11.log"));
    }

    /// <summary>
    /// Forget is the way out of a Discard recorded by mistake, and it is a per-row button rather than
    /// a bound command — so what it is wired to only shows when the row is on screen.
    /// </summary>
    [AvaloniaFact]
    public async Task ForgettingARowTakesTheRuleOutOfTheMemory()
    {
        await _memory.RememberAsync(_game, "d3d11.log", FileDisposition.Discard);

        var dialog = new DecisionManagerDialog(_game, _memory);
        await dialog.LoadAsync();
        dialog.Show();

        var forget = dialog.GetVisualDescendants().OfType<Button>()
                           .Single(b => (b.Content as string) == "Forget");
        forget.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await dialog.LastWrite;

        Assert.Null((await _memory.LoadAsync(_game)).For("d3d11.log"));
        Assert.True(dialog.FindControl<TextBlock>("EmptyText")!.IsVisible);
    }

    [AvaloniaFact]
    public async Task TheManagerSaysSoWhenNothingHasBeenDecided()
    {
        var dialog = new DecisionManagerDialog(_game, _memory);
        await dialog.LoadAsync();

        Assert.True(dialog.FindControl<TextBlock>("EmptyText")!.IsVisible);
    }
}
