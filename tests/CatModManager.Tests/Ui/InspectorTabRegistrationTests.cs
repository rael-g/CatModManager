using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CatModManager.PluginSdk;
using CatModManager.Ui;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CatModManager.Tests.Ui;

/// <summary>
/// The inspector strip is built from the registered tabs and nothing else, so the application's own
/// tabs get no treatment a plugin's cannot ask for — including being told they do not apply.
/// </summary>
public class InspectorTabRegistrationTests
{
    [AvaloniaFact]
    public void OurTabsComeFirstAndAPluginsFollow()
    {
        var (window, vm) = Shown();

        vm.InspectorTabs.Add(new FakeTab("Contributed", visible: true));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["INFO", "FILES", "TOOLS", "LOG", "Contributed"], Headers(window));
    }

    [AvaloniaFact]
    public void ATabThatSaysItDoesNotApplyIsNotShown()
    {
        var (window, vm) = Shown();

        vm.InspectorTabs.Add(new FakeTab("Contributed", visible: false));
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain("Contributed", Headers(window));
    }

    private sealed class FakeTab(string label, bool visible) : IInspectorTab
    {
        public string TabId    => label;
        public string TabLabel => label;

        public bool IsVisible(IModInfo? selectedMod) => visible;
        public object CreateView(IModInfo? mod) => new TextBlock { Text = label };
    }

    private static string[] Headers(Window window) =>
        window.FindControl<TabControl>("InspectorTabControl")!
            .Items.OfType<TabItem>().Select(t => (string)t.Header!).ToArray();

    private static (Window, MainWindowViewModel) Shown()
    {
        var vm     = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, vm);
    }
}
