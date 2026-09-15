using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Ui;
using CatModManager.Core.Services;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using Xunit;
using Microsoft.Extensions.DependencyInjection;

namespace CatModManager.Tests.Ui;

public class HeadlessUiTests
{
    /// <summary>
    /// Finds a named control anywhere below <paramref name="root"/>. FindControl only reaches the
    /// window's own name scope, and the inspector tabs are separate views with scopes of their own.
    /// </summary>
    private static T Descendant<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new Xunit.Sdk.XunitException($"No {typeof(T).Name} named '{name}' is on screen.");

    [AvaloniaFact]
    public void MainWindow_ShouldInitWithCorrectTitle()
    {
        var window = new MainWindow();
        Assert.Equal("The Schrödinger Cat Mod Manager", window.Title);
    }

    [AvaloniaFact]
    public void Inspector_Visibility_ReflectsSelectedMod()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        // Ensure services are initialized
        var vm = (MainWindowViewModel)window.DataContext!;
        if (vm == null)
        {
             // If not set in constructor (which it isn't), get from DI
             vm = app.Services!.GetRequiredService<MainWindowViewModel>();
             window.DataContext = vm;
        }
        
        window.Show();
        vm.ModList.SelectedMod = null; // Ensure it's null

        var inspectorContent = Descendant<StackPanel>(window, "InspectorContent");

        // Wait for layout/bindings
        Dispatcher.UIThread.RunJobs();

        Assert.False(inspectorContent.IsVisible, "Inspector should be hidden when SelectedMod is null");

        vm.ModList.SelectedMod = new CatModManager.Core.Models.Mod("Test", "path", 0, true, "Cat");
        Dispatcher.UIThread.RunJobs();
        
        Assert.True(inspectorContent.IsVisible, "Inspector should be visible when SelectedMod is set");
    }

    [AvaloniaFact]
    public void ModListBox_Exists_And_HasHeaders()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        window.DataContext = app.Services!.GetRequiredService<MainWindowViewModel>();
        
        window.Show();
        var listBox = window.FindControl<ListBox>("ModsListBox");
        Assert.NotNull(listBox);

        // Column headers are TextBlocks with class col-header
        var headers = window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(tb => tb.Classes.Contains("col-header"))
            .ToList();

        // The enabled column's header is the master checkbox itself, not a label.
        Assert.Equal(4, headers.Count);
        Assert.Equal("#", headers[0].Text);
        Assert.Equal("MOD NAME", headers[1].Text);
        Assert.Equal("CATEGORY", headers[2].Text);
        Assert.Equal("VERSION", headers[3].Text);
    }

    /// <summary>
    /// Tools are launched from the ▶ in the list, which selects nothing. A failure reported inside
    /// the editor panel — visible only while a tool is selected — is a failure reported nowhere.
    /// </summary>
    [AvaloniaFact]
    public void AToolsFailureIsReadableWithoutSelectingTheTool()
    {
        var window = new MainWindow();
        var vm = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        vm.Tools.SelectedTool = null;
        vm.Tools.StatusMessage = "Could not launch BodySlide";
        // Only the selected tab is built, and the message is unreadable from any other one anyway.
        vm.Inspector.SelectedTab = 2;
        Dispatcher.UIThread.RunJobs();

        var status = Descendant<TextBlock>(window, "ToolStatusMessage");

        // Effectively, not IsVisible: the message's own flag stayed true all along inside the
        // collapsed panel, which is exactly how nobody noticed.
        Assert.True(status.IsEffectivelyVisible);
        Assert.Equal("Could not launch BodySlide", status.Text);
    }

    /// <summary>
    /// The master checkbox is the ✓ column's header, and a binding that silently fails to reach the
    /// view model looks exactly like a list where nothing is enabled.
    /// </summary>
    [AvaloniaFact]
    public void TheEnabledColumnHeaderIsBoundToTheWholeDisplayedList()
    {
        var window = new MainWindow();
        var vm = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        var master = window.FindControl<CheckBox>("EnableAllDisplayed");
        Assert.NotNull(master);

        vm.ModList.AllMods.Add(new CatModManager.Core.Models.Mod("Sword", "/mods/Sword", 0) { IsEnabled = false });
        Dispatcher.UIThread.RunJobs();
        Assert.False(master.IsChecked);

        master.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.ModList.AllMods.Single(m => m.Name == "Sword").IsEnabled);
    }

    [AvaloniaFact]
    public void ProfileSelector_Binding_ReflectsViewModelState()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        var vm = app.Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        var selector = window.FindControl<ComboBox>("ProfileSelector");
        Assert.NotNull(selector);

        // Populate profiles and let ItemsSource binding settle
        vm.ProfileManager.AvailableProfiles.Clear();
        var first  = new ProfileSummary(1, "Profile 1");
        var second = new ProfileSummary(2, "Profile 2");
        vm.ProfileManager.AvailableProfiles.Add(first);
        vm.ProfileManager.AvailableProfiles.Add(second);
        Dispatcher.UIThread.RunJobs();

        // Test VM → UI direction (reliable in headless without full render pass)
        vm.ProfileManager.CurrentProfile = second;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(second, selector.SelectedItem);
    }

    [AvaloniaFact]
    public async Task LaunchButton_Click_StartsGame()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        var vm = app.Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        var launchButton = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Classes.Contains("launch-btn") && 
                                b.GetVisualDescendants().OfType<TextBlock>().Any(tb => tb.Text == "LAUNCH"));
        
        Assert.NotNull(launchButton);

        // ACT: Execute command on the UI thread or process it correctly
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            launchButton.Command?.Execute(null);
        });
        
        // Wait for any async updates triggered by the command
        Dispatcher.UIThread.RunJobs();
        
        // It might be "Launching..." or it might have already failed with "Auto-mount failed"
        // Both prove the command was wired and executed.
        Assert.NotEqual("Ready", vm.StatusMessage);
    }

    [AvaloniaFact]
    public void MountButton_IsBoundToTheVfsToggleCommand()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        var vm = app.Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        var mountButton = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Classes.Contains("mount-btn"));
        
        Assert.NotNull(mountButton);

        // The binding is "Vfs.ToggleMountCommand" — the coordinator's command, not the view
        // model's own ToggleMountCommand. This test asserted the latter and so could never pass;
        // it also fired the command, kicking off a real mount attempt for no assertion at all.
        // Reference identity is the whole point here: it catches the binding path silently
        // breaking when a property gets renamed, which XAML reports only at runtime.
        Assert.Same(vm.Vfs.ToggleMountCommand, mountButton.Command);
    }
}
