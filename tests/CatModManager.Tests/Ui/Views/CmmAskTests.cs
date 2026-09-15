using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Theme;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

/// <summary>
/// The confirmations and the one-line prompt, which the host used to own as three windows of its own
/// and the plugins could not reach at all.
/// </summary>
public class CmmAskTests
{
    private static Window Owner()
    {
        var owner = new Window();
        owner.Show();
        return owner;
    }

    private static Window Shown(Window owner)
    {
        Dispatcher.UIThread.RunJobs();
        return owner.OwnedWindows.Single();
    }

    private static Button ButtonSaying(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(b => (string?)b.Content == label);

    private static void Press(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public async Task ConfirmingAnswersYesAndDecliningAnswersNo()
    {
        var owner = Owner();

        var asked = CmmAsk.ConfirmAsync(owner, "Delete mod?", "This cannot be undone.");
        Press(ButtonSaying(Shown(owner), "Delete"));
        Assert.True(await asked);

        asked = CmmAsk.ConfirmAsync(owner, "Delete mod?", "This cannot be undone.");
        Press(ButtonSaying(Shown(owner), "Cancel"));
        Assert.False(await asked);
    }

    /// <summary>Closing the window unanswered is a no, never a yes.</summary>
    [AvaloniaFact]
    public async Task ADismissedConfirmationIsADecline()
    {
        var owner = Owner();

        var asked = CmmAsk.ConfirmAsync(owner, "Delete mod?");
        Shown(owner).Close();

        Assert.False(await asked);
    }

    /// <summary>
    /// The button says what pressing it does. Every confirmation used to say "Delete" in red,
    /// including the ones that unmount, adopt a folder or quit the app.
    /// </summary>
    [AvaloniaFact]
    public async Task TheButtonsAreNamedAfterWhatTheyDo()
    {
        var owner = Owner();

        var asked  = CmmAsk.ConfirmAsync(owner, "Unmount before closing?", "Skyrim is still mounted.",
                                         confirmLabel: "Unmount", cancelLabel: "Leave mounted",
                                         destructive: false);
        var dialog = Shown(owner);

        Assert.NotNull(ButtonSaying(dialog, "Unmount"));
        Assert.NotNull(ButtonSaying(dialog, "Leave mounted"));

        dialog.Close();
        await asked;
    }

    /// <summary>Red is for what cannot be undone, and is the default because most of these delete.</summary>
    [AvaloniaFact]
    public async Task OnlyADestructiveConfirmationWearsTheRedButton()
    {
        var owner = Owner();

        var deleting = CmmAsk.ConfirmAsync(owner, "Delete profile?");
        var deletes  = ButtonSaying(Shown(owner), "Delete");
        Assert.Contains(CmmControls.ClassOf(CmmButtonKind.Danger), deletes.Classes);
        Shown(owner).Close();
        await deleting;

        var unmounting = CmmAsk.ConfirmAsync(owner, "Unmount?", confirmLabel: "Unmount",
                                             destructive: false);
        var unmounts   = ButtonSaying(Shown(owner), "Unmount");
        Assert.DoesNotContain(CmmControls.ClassOf(CmmButtonKind.Danger), unmounts.Classes);
        Shown(owner).Close();
        await unmounting;
    }

    /// <summary>
    /// The tick box is a second answer, and it only means anything alongside a yes — a cancelled
    /// deletion that reported "and delete the folders too" would be read as an instruction.
    /// </summary>
    [AvaloniaFact]
    public async Task TheOptionIsOnlyAnAnswerWhenTheConfirmationIs()
    {
        var owner = Owner();

        var asked  = CmmAsk.ConfirmWithOptionAsync(owner, "Remove game?", null, "Also delete its folders");
        var dialog = Shown(owner);
        dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
        Press(ButtonSaying(dialog, "Cancel"));

        Assert.Equal((false, false), await asked);
    }

    [AvaloniaFact]
    public async Task TypedTextComesBackTrimmedAndBlankComesBackAsNothing()
    {
        var owner = Owner();

        var asked = CmmAsk.ForTextAsync(owner, "Rename profile", "Vanilla");
        var box   = Shown(owner).GetVisualDescendants().OfType<TextBox>().Single();
        box.Text  = "  Modded  ";
        Press(ButtonSaying(Shown(owner), "OK"));
        Assert.Equal("Modded", await asked);

        asked    = CmmAsk.ForTextAsync(owner, "Rename profile", "Vanilla");
        box      = Shown(owner).GetVisualDescendants().OfType<TextBox>().Single();
        box.Text = "   ";
        Press(ButtonSaying(Shown(owner), "OK"));
        Assert.Null(await asked);
    }
}
