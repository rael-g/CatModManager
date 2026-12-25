using Avalonia.Controls;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>The window of the first run, and that of what a new version left behind.</summary>
public partial class PluginOfferWindow : Window
{
    public PluginOfferWindow() => InitializeComponent();

    public PluginOfferWindow(PluginOfferViewModel model) : this()
    {
        model.Dialogs = new PluginDialogs(this);
        model.Done += Close;
        DataContext = model;
        Opened += async (_, _) => await model.LoadAsync();
        Closed += (_, _) =>
        {
            model.WindowClosed();
            model.Dispose();
        };
    }
}
