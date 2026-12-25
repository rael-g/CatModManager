using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using CatModManager.Theme;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>The questions about plugins, over one window.</summary>
internal sealed class PluginDialogs(Window owner) : IPluginDialogs
{
    public Task<bool> ConfirmInstallAsync(PluginQuestion question)
    {
        var plugins = new StackPanel { Spacing = 12 };
        foreach (var plugin in question.Plugins)
        {
            var lines = new StackPanel { Spacing = 2 };
            lines.Children.Add(new TextBlock
            {
                Text = plugin.Name, FontSize = 12, FontWeight = Avalonia.Media.FontWeight.SemiBold,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            });
            foreach (var line in plugin.Lines) lines.Children.Add(CmmControls.Muted(line, 12));
            plugins.Children.Add(lines);
        }

        var body = CmmAsk.Heading(question.Title);
        body.Spacing = 12;
        body.VerticalAlignment = VerticalAlignment.Top;
        body.Children.Add(new ScrollViewer { MaxHeight = 440, Content = plugins });
        body.Children.Add(new TextBlock
        {
            Text = PluginQuestion.Powers, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Foreground = CmmPalette.Brushes.StatusWarning,
        });

        return new CmmDialog<bool>(question.Confirm + " plugins", body)
            .Choice("Cancel", false)
            .Primary(question.Confirm, true)
            .Size(440)
            .ShowAsync(owner);
    }

    public async Task<(bool Confirmed, bool DeleteData)> ConfirmUninstallAsync(string name) =>
        await CmmAsk.ConfirmWithOptionAsync(owner, $"Uninstall {name}?",
            "It is gone when CMM next opens. Its data stays unless you delete it too.", "Delete its data too",
            confirmLabel: "Uninstall");

    public Task<string?> PickPackageAsync() => CmmPick.FileAsync(owner, "Install Plugin From File",
        [CmmPick.Kind("Plugin packages", "*.nupkg"), CmmPick.AnyFile]);
}
