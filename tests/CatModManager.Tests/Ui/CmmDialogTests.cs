using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Theme;
using Xunit;

namespace CatModManager.Tests.Ui;

/// <summary>
/// The shared dialog answers with what the clicked button is worth, and distinguishes declining from
/// never answering — a window closed by its title bar is not a "no".
/// </summary>
public class CmmDialogTests
{
    private enum Answer { Keep, Replace }

    [AvaloniaFact]
    public async Task TheAnswerIsWhatTheClickedButtonIsWorth()
    {
        var owner = Shown();
        var task  = new CmmDialog<Answer>("Overwrite", new TextBlock { Text = "It is already there." })
            .Choice("Keep", Answer.Keep)
            .Primary("Replace", Answer.Replace)
            .ShowAsync(owner);

        Click(Dialog(owner), "Replace");

        Assert.Equal(Answer.Replace, await task);
    }

    [AvaloniaFact]
    public async Task ClosingWithoutAnsweringIsNotTheSameAsDeclining()
    {
        var owner = Shown();
        var task  = new CmmDialog<Answer>("Overwrite", new TextBlock { Text = "It is already there." })
            .Choice("Keep", Answer.Keep)
            .Primary("Replace", Answer.Replace)
            .ShowAsync(owner);

        Dialog(owner).Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(await task);
    }

    [AvaloniaFact]
    public async Task AnswersReadLeftToRightInTheOrderTheyWereAdded()
    {
        var owner = Shown();
        var task  = new CmmDialog<Answer>("Overwrite", new TextBlock())
            .Choice("Keep", Answer.Keep)
            .Primary("Replace", Answer.Replace)
            .ShowAsync(owner);

        var dialog = Dialog(owner);
        Assert.Equal(["Keep", "Replace"], Buttons(dialog).Select(b => (string)b.Content!));

        dialog.Close();
        await task;
    }

    private static Window Shown()
    {
        var window = new Window();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Window Dialog(Window owner)
    {
        Dispatcher.UIThread.RunJobs();
        return owner.OwnedWindows.OfType<Window>().Single();
    }

    private static Button[] Buttons(Window dialog) =>
        dialog.GetVisualDescendants().OfType<Button>().ToArray();

    private static void Click(Window dialog, string label)
    {
        var button = Buttons(dialog).Single(b => (string)b.Content! == label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}
