using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace CatModManager.Theme;

/// <summary>
/// The questions asked often enough to have a shape: a heading with a line under it, and either two
/// answers or one line of text.
///
/// <see cref="CmmDialog{T}"/> is the general form and takes any body. This is what to reach for
/// first, so that a confirmation looks like every other confirmation instead of being assembled
/// again from a StackPanel and two TextBlocks.
/// </summary>
public static class CmmAsk
{
    /// <summary>
    /// A heading with a muted line under it — what a dialog that only has something to say looks
    /// like. Public because a caller with more to show builds this and adds to it, rather than
    /// starting from nothing.
    /// </summary>
    public static StackPanel Heading(string title, string? detail = null)
    {
        var panel = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

        panel.Children.Add(new TextBlock
        {
            Text         = title,
            FontSize     = 14,
            FontWeight   = FontWeight.SemiBold,
            Foreground   = CmmPalette.Brushes.TextPrimary,
            TextWrapping = TextWrapping.Wrap,
        });

        if (!string.IsNullOrEmpty(detail))
            panel.Children.Add(CmmControls.Muted(detail, 12));

        return panel;
    }

    /// <param name="confirmLabel">The verb the confirming button carries out.</param>
    /// <param name="cancelLabel">
    /// The verb declining carries out. Worth setting whenever "Cancel" would name the wrong thing —
    /// closing the app without unmounting is not cancelling the close.
    /// </param>
    /// <param name="destructive">
    /// Whether confirming destroys something. Colour only, and red on every confirmation is red
    /// nobody reads.
    /// </param>
    /// <param name="windowTitle">What the title bar says. The question itself is the heading.</param>
    /// <returns>False when declined, and when the window was closed unanswered.</returns>
    public static Task<bool> ConfirmAsync(Window owner, string title, string? detail = null,
                                          string confirmLabel = "Delete",
                                          string cancelLabel  = "Cancel",
                                          bool   destructive  = true,
                                          string windowTitle  = "Confirm")
        => Dialog(windowTitle, Heading(title, detail), confirmLabel, cancelLabel, destructive)
            .ShowAsync(owner);

    /// <summary>
    /// A confirmation carrying a second answer: a tick box read along with the yes/no. Beats a
    /// second dialog for a confirmation that has a variant — deleting a game, with or without the
    /// folders it owns.
    /// </summary>
    /// <returns>The option is false whenever the confirmation is.</returns>
    public static async Task<(bool Confirmed, bool Option)> ConfirmWithOptionAsync(
        Window owner, string title, string? detail, string optionLabel,
        string confirmLabel = "Delete", string cancelLabel = "Cancel", bool destructive = true,
        string windowTitle = "Confirm")
    {
        var option = new CheckBox
        {
            Content    = optionLabel,
            FontSize   = 12,
            Foreground = CmmPalette.Brushes.TextPrimary,
            Margin     = new Avalonia.Thickness(0, 6, 0, 0),
        };

        var body = Heading(title, detail);
        body.Children.Add(option);

        bool confirmed = await Dialog(windowTitle, body, confirmLabel, cancelLabel, destructive)
            .ShowAsync(owner);

        return (confirmed, confirmed && option.IsChecked == true);
    }

    /// <summary>
    /// Asks for one line of text. Enter accepts, and the text arrives trimmed.
    /// </summary>
    /// <returns>Null when declined, and when nothing but whitespace was typed.</returns>
    public static Task<string?> ForTextAsync(Window owner, string header, string initialValue = "")
    {
        var box = new TextBox { Text = initialValue, Margin = new Avalonia.Thickness(0, 12, 0, 0) };

        var body = Heading(header);
        body.Children.Add(box);

        string? Typed() => string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();

        return new CmmDialog<string?>(header, body)
            .Choice("Cancel", (string?)null)
            .Primary("OK", Typed)
            .Size(360)
            .WhenOpened((_, answer) =>
            {
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) answer(Typed()); };
                box.SelectAll();
                box.Focus();
            })
            .ShowAsync(owner);
    }

    /// <summary>
    /// Says something and waits to be dismissed. One button, because a refusal has no second answer
    /// — offering "Cancel" next to it asks the user to choose between two words for the same thing.
    /// </summary>
    public static Task TellAsync(Window owner, string title, string? detail = null,
                                 string dismissLabel = "OK",
                                 string windowTitle  = "")
        => new CmmDialog<bool>(string.IsNullOrEmpty(windowTitle) ? title : windowTitle,
                               Heading(title, detail))
            .Primary(dismissLabel, true)
            .Size(360)
            .ShowAsync(owner);

    private static CmmDialog<bool> Dialog(string title, Control body, string confirmLabel,
                                          string cancelLabel, bool destructive)
    {
        var dialog = new CmmDialog<bool>(title, body).Choice(cancelLabel, false).Size(360);

        return destructive ? dialog.Danger(confirmLabel, true)
                           : dialog.Primary(confirmLabel, true);
    }
}
