using Avalonia.Controls;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

public partial class PluginsWindow : Window
{
    public PluginsWindow() => InitializeComponent();

    public PluginsWindow(PluginsViewModel model, string? find = null) : this()
    {
        model.Dialogs = new PluginDialogs(this);
        DataContext = model;
        CloseButton.Click += (_, _) => Close();
        Opened += async (_, _) =>
        {
            var finding = find == null ? null : model.FindAsync(find);
            await model.OpenAsync();
            if (finding != null) await finding;
        };
        Closed += (_, _) => model.Dispose();
    }
}
