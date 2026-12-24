using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

public class DownloadsViewTests
{
    [AvaloniaFact]
    public void ALongListBuildsOnlyTheRowsOnScreen()
    {
        var state = Substitute.For<IModManagerState>();
        state.Games.Returns([new ManagedGame(1, "One", true)]);
        var downloads = new FakeDownloads();
        for (var id = 1; id <= 300; id++) downloads.Add(id, DownloadState.Queued);
        var view = new DownloadsView
        {
            DataContext = new DownloadsViewModel(state, downloads, Substitute.For<IPluginLogger>())
        };
        var window = new Window { Content = view, Width = 800, Height = 600 };

        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(view.GetVisualDescendants().OfType<ListBoxItem>().Count(), 1, 40);
        window.Close();
    }
}
