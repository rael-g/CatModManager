using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CatModManager.Theme;

namespace CmmPlugin.REEngine.Installers;

/// <summary>
/// Asks which variants of a RE Engine archive to install, when it holds several top-level folders
/// in the Fluffy Mod Manager convention. Each chosen variant becomes its own mod entry.
/// </summary>
internal static class ReEngineVariantPicker
{
    /// <summary>
    /// The variants the user chose, or an empty list when the dialog was declined or closed. The
    /// first variant starts ticked so the common case — installing one — is a single click.
    /// </summary>
    public static async Task<IReadOnlyList<string>> AskAsync(Window owner, IReadOnlyList<string> variantNames)
    {
        var boxes = variantNames
            .Select(name => new CheckBox { Content = name, IsChecked = false, Foreground = CmmPalette.Brushes.TextPrimary })
            .ToList();

        if (boxes.Count > 0) boxes[0].IsChecked = true;

        var list = new StackPanel { Spacing = 4 };
        foreach (var box in boxes) list.Children.Add(box);

        var body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text         = "This archive contains multiple variants. Choose which to install:",
                    FontSize     = 12,
                    Foreground   = CmmPalette.Brushes.TextPrimary,
                    TextWrapping = TextWrapping.Wrap,
                },
                new ScrollViewer { Content = list },
            }
        };

        bool install = await new CmmDialog<bool>("Select variant(s) to install", body)
            .Size(480, Math.Min(140 + variantNames.Count * 30, 520))
            .Choice("Cancel", false)
            .Primary("Install selected", true)
            .ShowAsync(owner) == true;

        return install
            ? boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Content!).ToList()
            : [];
    }
}
