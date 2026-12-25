using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views.Inspector;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

public class LogTabViewTests
{
    private const double InspectorMargin = 12;

    [AvaloniaFact]
    public void TheLinesKeepClearOfTheBorder()
    {
        var vm = new LogTabViewModel(Substitute.For<IModManagerState>());
        vm.Add(new LogLine(new string('x', 40) + " " + new string('y', 40), IsError: false));
        var view = new LogTabView { DataContext = vm };
        var window = new Window { Content = view, Width = 380, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var line = view.GetVisualDescendants().OfType<ListBoxItem>().Single();
        var text = line.GetVisualDescendants().OfType<TextBlock>().Single();
        var at = text.TranslatePoint(default, view)!.Value;

        Assert.Equal(InspectorMargin, at.X);
        Assert.InRange(at.X + text.Bounds.Width, 0, view.Bounds.Width - InspectorMargin);
        window.Close();
    }
}
