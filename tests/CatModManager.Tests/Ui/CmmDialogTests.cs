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
/// The shared dialog answers with what the clicked button is worth, and a window closed by its title
/// bar answers with what the dialog said dismissal is worth.
/// </summary>
public class CmmDialogTests
{
    private enum Answer { Keep, Replace, Nothing }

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

    /// <summary>
    /// Closing the window is an answer, and the dialog is the one that says which. Without
    /// <c>Dismissed</c> it would be <c>default(Answer)</c> — here <c>Keep</c>, which is a real
    /// choice, so a window shut unread would come back as a decision nobody made.
    /// </summary>
    [AvaloniaFact]
    public async Task ClosingWithoutAnsweringGivesWhatTheDialogSaidDismissalIsWorth()
    {
        var owner = Shown();
        var task  = new CmmDialog<Answer>("Overwrite", new TextBlock { Text = "It is already there." })
            .Choice("Keep", Answer.Keep)
            .Primary("Replace", Answer.Replace)
            .Dismissed(Answer.Nothing)
            .ShowAsync(owner);

        Dialog(owner).Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Answer.Nothing, await task);
    }

    /// <summary>
    /// An answer the body holds rather than the button: read when pressed, not when the dialog was
    /// put together.
    /// </summary>
    [AvaloniaFact]
    public async Task AnAnswerReadFromTheBodyIsTakenAtTheMomentOfTheClick()
    {
        var owner = Shown();
        var box   = new TextBox { Text = "before" };
        var task  = new CmmDialog<string?>("Rename", box)
            .Primary("OK", () => box.Text)
            .ShowAsync(owner);

        box.Text = "after";
        Click(Dialog(owner), "OK");

        Assert.Equal("after", await task);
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
