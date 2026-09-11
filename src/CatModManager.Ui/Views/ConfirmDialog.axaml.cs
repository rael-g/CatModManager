using Avalonia.Controls;
using Avalonia.Interactivity;
using CatModManager.Theme;

namespace CatModManager.Ui.Views;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog() => InitializeComponent();

    /// <summary>
    /// Whether the optional checkbox was ticked. Meaningless unless the dialog was built with an
    /// <paramref name="optionLabel"/>. Read after awaiting the dialog — it is a second answer
    /// alongside the yes/no, which beats a second dialog for a confirmation that has a variant.
    /// </summary>
    public bool IsOptionChecked { get; private set; }

    /// <param name="confirmLabel">The verb the confirming button carries out.</param>
    /// <param name="cancelLabel">
    /// The verb declining carries out. Worth setting whenever "Cancel" would name the wrong thing —
    /// closing the app without unmounting is not cancelling the close.
    /// </param>
    /// <param name="destructive">
    /// Whether confirming destroys something. Colour only, and red on every confirmation is red
    /// nobody reads.
    /// </param>
    public ConfirmDialog(string title, string body, string? optionLabel = null,
                         string confirmLabel = "Delete", string cancelLabel = "Cancel",
                         bool destructive = true)
    {
        InitializeComponent();
        this.FindControl<TextBlock>("TitleText")!.Text = title;
        this.FindControl<TextBlock>("BodyText")!.Text = body;

        var confirm = this.FindControl<Button>("ConfirmBtn")!;
        var cancel  = this.FindControl<Button>("CancelBtn")!;

        confirm.Content = confirmLabel;
        cancel.Content  = cancelLabel;

        if (!destructive)
            confirm.Background = CmmPalette.Brushes.Accent;

        var option = this.FindControl<CheckBox>("OptionCheck")!;
        if (optionLabel != null)
        {
            option.Content   = optionLabel;
            option.IsVisible = true;
        }

        confirm.Click += (_, _) =>
        {
            IsOptionChecked = option.IsChecked == true;
            Close(true);
        };
        cancel.Click += (_, _) => Close(false);
    }
}
