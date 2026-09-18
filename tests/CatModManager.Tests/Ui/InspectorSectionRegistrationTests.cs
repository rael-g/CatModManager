using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using CatModManager.Capabilities;
using CatModManager.PluginSdk;
using CatModManager.Ui;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CatModManager.Tests.Ui;

/// <summary>
/// A contributed block lands inside a tab that already exists, and only where that tab made room for
/// it — which is what separates this from contributing a whole tab.
/// </summary>
public class InspectorSectionRegistrationTests
{
    [AvaloniaFact]
    public void ASectionLandsInTheTabItNamed()
    {
        var (window, host) = Shown();

        host.RegisterInspectorSection(new FakeSection("cmm.info", "one"));
        Rebuild(window);

        Assert.Equal(["one"], SectionTexts(window, "INFO"));
    }

    [AvaloniaFact]
    public void SectionsReadInTheOrderTheyAskedFor()
    {
        var (window, host) = Shown();

        host.RegisterInspectorSection(new FakeSection("cmm.info", "last",  order: 90));
        host.RegisterInspectorSection(new FakeSection("cmm.info", "first", order: 10));
        Rebuild(window);

        Assert.Equal(["first", "last"], SectionTexts(window, "INFO"));
    }

    /// <summary>
    /// FILES opens no room for sections. Naming it has to show nothing rather than land the block
    /// somewhere the tab did not design for.
    /// </summary>
    [AvaloniaFact]
    public void ATabWithNoRoomForSectionsTakesNone()
    {
        var (window, host) = Shown();

        host.RegisterInspectorSection(new FakeSection("cmm.files", "nowhere"));
        Rebuild(window);

        Assert.Empty(SectionTexts(window, "FILES"));
        Assert.Empty(SectionTexts(window, "INFO"));
    }

    [AvaloniaFact]
    public void ASectionThatSaysItDoesNotApplyIsNotShown()
    {
        var (window, host) = Shown();

        host.RegisterInspectorSection(new FakeSection("cmm.info", "quiet", visible: false));
        Rebuild(window);

        Assert.Empty(SectionTexts(window, "INFO"));
    }

    /// <summary>A plugin that throws while building its block must not take the inspector with it.</summary>
    [AvaloniaFact]
    public void ASectionThatThrowsDoesNotCostTheOthers()
    {
        var (window, host) = Shown();

        host.RegisterInspectorSection(new ThrowingSection());
        host.RegisterInspectorSection(new FakeSection("cmm.info", "survivor", order: 90));
        Rebuild(window);

        Assert.Equal(["survivor"], SectionTexts(window, "INFO"));
    }

    /// <summary>
    /// The host is invisible while empty: an inspector with no contributions must not grow a gap
    /// where the blocks would go.
    /// </summary>
    [AvaloniaFact]
    public void TheRoomIsInvisibleUntilSomethingFillsIt()
    {
        var (window, host) = Shown();

        Assert.False(Room(window, "INFO")!.IsVisible);

        host.RegisterInspectorSection(new FakeSection("cmm.info", "one"));
        Rebuild(window);

        Assert.True(Room(window, "INFO")!.IsVisible);
    }

    private sealed class FakeSection(string tabId, string text, bool visible = true, int order = 0)
        : IInspectorSection
    {
        public string SectionId => text;
        public string TabId     => tabId;
        public int    Order     => order;

        public bool IsVisible(IModInfo? selectedMod) => visible;
        public object CreateView(IModInfo? mod) => new TextBlock { Text = text };
    }

    private sealed class ThrowingSection : IInspectorSection
    {
        public string SectionId => "boom";
        public string TabId     => "cmm.info";
        public int    Order     => 10;

        public bool IsVisible(IModInfo? selectedMod) => true;
        public object CreateView(IModInfo? mod) => throw new System.InvalidOperationException("boom");
    }

    private static CmmSectionHost? Room(Window window, string tabHeader) =>
        window.FindControl<TabControl>("InspectorTabControl")!
            .Items.OfType<TabItem>().FirstOrDefault(t => (string)t.Header! == tabHeader)
            ?.Content is Control view
                ? view.GetLogicalDescendants().OfType<CmmSectionHost>().FirstOrDefault()
                : null;

    private static string[] SectionTexts(Window window, string tabHeader) =>
        Room(window, tabHeader)?.Children.OfType<TextBlock>().Select(t => t.Text!).ToArray() ?? [];

    /// <summary>
    /// Sections are read while a tab's view is built, and registering one does not itself ask for
    /// that. Touching the tab collection is how the window is told to build again.
    /// </summary>
    private static void Rebuild(Window window)
    {
        var vm = (MainWindowViewModel)window.DataContext!;
        vm.InspectorTabs.Add(new FakeTab());
        vm.InspectorTabs.RemoveAt(vm.InspectorTabs.Count - 1);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class FakeTab : IInspectorTab
    {
        public string TabId    => "test.nudge";
        public string TabLabel => "NUDGE";

        public bool IsVisible(IModInfo? selectedMod) => false;
        public object CreateView(IModInfo? mod) => new TextBlock();
    }

    private static (Window, UiExtensionHost) Shown()
    {
        var services = ((App)Application.Current!).Services!;
        var host     = services.GetRequiredService<UiExtensionHost>();
        host.InspectorSections.Clear();

        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window   = new MainWindow { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, host);
    }
}
