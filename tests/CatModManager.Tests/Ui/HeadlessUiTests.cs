using NSubstitute;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.PluginSdk;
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

    private static T Descendant<T>(Visual root) where T : Control =>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault()
        ?? throw new Xunit.Sdk.XunitException($"No {typeof(T).Name} is on screen.");

    /// <summary>
    /// Each inspector tab binds to a view model of its own, and a wrong one shows up only here: as a
    /// tab that draws nothing.
    /// </summary>
    [AvaloniaFact]
    public void EveryInspectorTabRendersItsOwnContent()
    {
        var services = ((App)Application.Current!).Services!;
        var vm = services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = vm };
        window.Show();

        var tool = vm.Tools.AddBlankTool();
        tool.Name = "Rendered tool";
        vm.ModList.SelectedMod = new CatModManager.Core.Models.Mod("Rendered mod", "/mods/rendered", 0, "Cat");
        services.GetRequiredService<ILogService>().Log("Rendered line");

        string[] Texts<T>(int tab) where T : Control
        {
            vm.Inspector.SelectedTab = tab;
            Dispatcher.UIThread.RunJobs();
            var view = Descendant<T>(window);
            return view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)
                .Concat(view.GetVisualDescendants().OfType<TextBox>().Select(t => t.Text))
                .OfType<string>().ToArray();
        }

        try
        {
            Assert.Contains("Rendered mod",  Texts<CatModManager.Ui.Views.Inspector.InfoTabView>(0));
            Assert.Contains("Rendered mod",  Texts<CatModManager.Ui.Views.Inspector.FilesTabView>(1));
            Assert.Contains("Rendered tool", Texts<CatModManager.Ui.Views.Inspector.ToolsTabView>(2));
            Assert.Contains(Texts<CatModManager.Ui.Views.Inspector.LogTabView>(3), t => t.Contains("Rendered line"));
        }
        finally
        {
            vm.Tools.RemoveTool(tool);
            vm.Inspector.SelectedTab = 0;
            vm.ModList.SelectedMod = null;
        }
    }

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
        var vm = (MainWindowViewModel)window.DataContext!;
        if (vm == null)
        {
             vm = app.Services!.GetRequiredService<MainWindowViewModel>();
             window.DataContext = vm;
        }
        
        window.Show();
        vm.ModList.SelectedMod = null;

        var inspectorContent = Descendant<StackPanel>(window, "InspectorContent");

        Dispatcher.UIThread.RunJobs();

        Assert.False(inspectorContent.IsVisible, "Inspector should be hidden when SelectedMod is null");

        vm.ModList.SelectedMod = new CatModManager.Core.Models.Mod("Test", "path", 0, "Cat");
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
        var listBox = window.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(c => c.Name == "ModsListBox");
        Assert.NotNull(listBox);

        var headers = window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(tb => tb.Classes.Contains("col-header"))
            .ToList();

        Assert.Equal(4, headers.Count);
        Assert.Equal("#", headers[0].Text);
        Assert.Equal("MOD NAME", headers[1].Text);
        Assert.Equal("GROUPS", headers[2].Text);
        Assert.Equal("VERSION", headers[3].Text);
    }

    /// <summary>
    /// The list lives in a control of its own, and a lookup by name from the window would silently
    /// find nothing — which is what happened. Selecting a row has to still reach the view model.
    /// </summary>
    [AvaloniaFact]
    public void SelectingARow_ReachesTheViewModel()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        var vm = app.Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        var listBox = window.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(c => c.Name == "ModsListBox");
        Assert.NotNull(listBox);
        Assert.NotNull(listBox.ContextMenu);

        vm.Library.AllMods.Clear();
        vm.Library.AllMods.Add(new CatModManager.Core.Models.Mod("Picked", "path", 0, "Cat"));
        vm.ModList.RebuildDisplayedMods();
        Dispatcher.UIThread.RunJobs();

        listBox.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Picked", Assert.Single(vm.ModList.SelectedMods).Name);
    }

    /// <summary>
    /// The context menu, the Mod menu and the buttons for a multiple selection are three ways into
    /// the same registered actions.
    /// </summary>
    [AvaloniaFact]
    public void EveryWayIntoTheModActionsOffersTheRegisteredOnes()
    {
        var window = new MainWindow();
        var vm = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        vm.Library.AllMods.Clear();
        vm.Library.AllMods.Add(new CatModManager.Core.Models.Mod("Alpha", "/mods/alpha", 1, "Cat"));
        vm.Library.AllMods.Add(new CatModManager.Core.Models.Mod("Beta",  "/mods/beta",  0, "Cat"));
        vm.ModList.RebuildDisplayedMods();
        Dispatcher.UIThread.RunJobs();

        var list = window.GetVisualDescendants().OfType<ListBox>().First(c => c.Name == "ModsListBox");
        list.SelectAll();
        Dispatcher.UIThread.RunJobs();
        list.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs());

        static string?[] Labels(ItemsControl menu) =>
            menu.Items.OfType<MenuItem>().Select(i => i.Header as string).ToArray();

        var context = Labels(list.ContextMenu!);
        var modMenu = Labels(window.FindControl<MenuItem>("ModMenu")!);
        var buttons = window.FindControl<StackPanel>("SelectionActions")!.Children.OfType<Panel>()
            .SelectMany(p => p.Children.OfType<Button>()).Select(b => b.Content as string).ToArray();

        Assert.Contains("Remove Mod", context);
        Assert.Contains("Add to group", context);
        Assert.Equal(context, modMenu);
        Assert.Contains("Disable", buttons);
        Assert.Contains("Remove Mod", buttons);
    }

    [AvaloniaFact]
    public void DecliningTheConfirmationKeepsTheMod()
    {
        var services = ((App)Application.Current!).Services!;
        var vm    = services.GetRequiredService<MainWindowViewModel>();
        var state = services.GetRequiredService<CatModManager.PluginSdk.IModManagerState>();
        var mod   = new CatModManager.Core.Models.Mod("Alpha", "/mods/alpha", 0, "Cat");
        vm.Library.AllMods.Clear();
        vm.Library.AllMods.Add(mod);
        vm.ConfirmModRemoval = (_, _) => System.Threading.Tasks.Task.FromResult(false);

        var removed = state.RemoveModsAsync([mod]);

        Assert.True(removed.IsCompletedSuccessfully);
        Assert.False(removed.Result);
        Assert.Contains(mod, vm.Library.AllMods);
    }

    /// <summary>A capture folder's files exist nowhere else, so nothing removes one by asking.</summary>
    [AvaloniaFact]
    public void ACaptureFolderIsNotRemovedAndTheUserIsNotAsked()
    {
        var services = ((App)Application.Current!).Services!;
        var vm    = services.GetRequiredService<MainWindowViewModel>();
        var state = services.GetRequiredService<CatModManager.PluginSdk.IModManagerState>();
        var mod   = new CatModManager.Core.Models.Mod("Captured", "/mods/captured", 0, "Cat") { IsOverwrite = true };
        vm.Library.AllMods.Clear();
        vm.Library.AllMods.Add(mod);
        var asked = false;
        vm.ConfirmModRemoval = (_, _) => { asked = true; return System.Threading.Tasks.Task.FromResult(true); };

        Assert.False(state.RemoveModsAsync([mod]).Result);
        Assert.False(asked);
        Assert.Contains(mod, vm.Library.AllMods);
    }

    [AvaloniaFact]
    public void ClickingTheCheckboxOfASelectedRowReachesTheWholeSelection()
    {
        var window = new MainWindow();
        var vm = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        var alpha = new CatModManager.Core.Models.Mod("Alpha", "/mods/alpha", 1, "Cat");
        var beta  = new CatModManager.Core.Models.Mod("Beta",  "/mods/beta",  0, "Cat");
        vm.Library.AllMods.Clear();
        vm.Library.AllMods.Add(alpha);
        vm.Library.AllMods.Add(beta);
        vm.ModList.RebuildDisplayedMods();
        Dispatcher.UIThread.RunJobs();

        var list = window.GetVisualDescendants().OfType<ListBox>().First(c => c.Name == "ModsListBox");
        list.SelectAll();
        Dispatcher.UIThread.RunJobs();

        var box = list.GetVisualDescendants().OfType<CheckBox>().First(c => c.DataContext == alpha);
        box.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        box.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        Assert.False(alpha.IsEnabled);
        Assert.False(beta.IsEnabled);
    }

    /// <summary>
    /// <see cref="CatModManager.PluginSdk.IModManagerState.SetLoadOrder"/> drops anything that is
    /// not the mod itself, so a contribution has to be handed the same object the list holds.
    /// </summary>
    [AvaloniaFact]
    public void AnInspectorTabIsHandedTheModTheListHolds()
    {
        var window = new MainWindow();
        var vm = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        CatModManager.PluginSdk.IModInfo? handed = null;
        var tab = Substitute.For<CatModManager.PluginSdk.IInspectorTab>();
        tab.IsVisible(Arg.Do<CatModManager.PluginSdk.IModInfo?>(m => handed = m)).Returns(false);
        vm.InspectorTabs.Add(tab);

        var mod = new CatModManager.Core.Models.Mod("Picked", "/mods/picked", 0, "Cat");
        vm.ModList.SelectedMod = mod;
        vm.InspectorTabs.Remove(tab);

        Assert.Same(mod, handed);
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

        vm.Tools.StatusMessage = "Could not launch BodySlide";
        vm.Inspector.SelectedTab = 2;
        Dispatcher.UIThread.RunJobs();

        var tools = (ToolsTabViewModel)Descendant<CatModManager.Ui.Views.Inspector.ToolsTabView>(window).DataContext!;
        tools.SelectedTool = null;
        Dispatcher.UIThread.RunJobs();

        var status = Descendant<TextBlock>(window, "ToolStatusMessage");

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

        var master = window.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => c.Name == "EnableAllDisplayed");
        Assert.NotNull(master);

        vm.Library.AllMods.Add(new CatModManager.Core.Models.Mod("Sword", "/mods/Sword", 0) { IsEnabled = false });
        Dispatcher.UIThread.RunJobs();
        Assert.False(master.IsChecked);

        master.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Library.AllMods.Single(m => m.Name == "Sword").IsEnabled);
    }

    [AvaloniaFact]
    public void ProfileSelector_Binding_ReflectsViewModelState()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        var vm = app.Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        var selector = window.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c => c.Name == "ProfileSelector");
        Assert.NotNull(selector);

        vm.ProfileManager.AvailableProfiles.Clear();
        var first  = new ProfileSummary(1, "Profile 1");
        var second = new ProfileSummary(2, "Profile 2");
        vm.ProfileManager.AvailableProfiles.Add(first);
        vm.ProfileManager.AvailableProfiles.Add(second);
        Dispatcher.UIThread.RunJobs();

        vm.ProfileManager.CurrentProfile = second;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(second.Id, Assert.IsType<GameProfile>(selector.SelectedItem).Id);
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

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            launchButton.Command?.Execute(null);
        });
        
        Dispatcher.UIThread.RunJobs();
        
        Assert.NotEqual("Ready", vm.StatusMessage);
    }

    [AvaloniaFact]
    public void TheTopMenusAreFilledFromTheRegistry()
    {
        var window = new MainWindow();
        window.DataContext = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        string[] In(string menu) => window.FindControl<Menu>("TopMenu")!.Items.OfType<MenuItem>()
            .Single(m => (string?)m.Header == menu).Items.OfType<MenuItem>().Select(i => (string)i.Header!).ToArray();

        Assert.Equal(["Add Mod", "_Rescan Mods Folder", "Open Folder", "E_xit"], In("_File"));
        Assert.Equal(["_Add Game", "_Edit Game…", "Re_move Game", "_Switch To", "Mount", "_Launch Game",
                      "Manage File _Decisions…"], In("_Game").Take(7));
        Assert.Equal(["_New Profile", "D_uplicate Profile", "_Rename Profile", "_Import Recipe…", "_Export Recipe…", "_Delete Profile", "_Switch To"],
                     In("_Profile"));
        Assert.Equal(["Add _Tool…", "_Browse Plugins…", "Active _Plugins"], In("_Tools"));
    }

    [AvaloniaFact]
    public void TheSidebarShowsTheRegisteredSectionsInOrder()
    {
        var window = new MainWindow();
        window.DataContext = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var titles = window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Classes.Contains("sidebar-section-header")).Select(t => t.Text);

        Assert.Equal(["GAME", "PROFILE", "ACTIONS", "OPEN FOLDER"], titles);
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("mount-btn"));
    }

    /// <summary>The list and the overrides screen share one inspector, and only one holds a selection.</summary>
    [AvaloniaFact]
    public void InspectingACaptureFolderLetsGoOfTheListsSelectionAndBack()
    {
        var services = ((App)Application.Current!).Services!;
        var vm      = services.GetRequiredService<MainWindowViewModel>();
        var state   = services.GetRequiredService<IModManagerState>();
        var mod     = new CatModManager.Core.Models.Mod("Alpha",    "/mods/alpha",    1, "Cat");
        var capture = new CatModManager.Core.Models.Mod("Captured", "/mods/captured", 0, "Cat") { IsOverwrite = true };
        vm.Library.AllMods.Clear();
        vm.Library.AllMods.Add(mod);
        vm.Library.AllMods.Add(capture);
        vm.ModList.SelectedMod = mod;
        Assert.Same(mod, state.InspectedMod);

        state.InspectedMod = capture;
        Assert.Null(vm.ModList.SelectedMod);
        Assert.Same(capture, state.InspectedMod);

        vm.ModList.SelectedMod = mod;
        Assert.Same(mod, state.InspectedMod);
    }

    /// <summary>A row shows what its mod says of itself, and keeps up with it.</summary>
    [AvaloniaFact]
    public void ARowFollowsItsMod()
    {
        var window = new MainWindow();
        var vm = ((App)Application.Current!).Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();
        var mod = new CatModManager.Core.Models.Mod("Alpha", "/mods/alpha", 0, "Gameplay");
        vm.Library.AllMods.Clear();
        vm.Library.AllMods.Add(mod);
        Dispatcher.UIThread.RunJobs();

        mod.JoinGroup("Armor");
        mod.InstallError = "disk full";
        Dispatcher.UIThread.RunJobs();

        var list  = window.GetVisualDescendants().OfType<ListBox>().First(c => c.Name == "ModsListBox");
        var texts = list.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
        Assert.Contains(texts, t => t.Text == "Gameplay, Armor");
        Assert.Contains(texts, t => t.Text == "INSTALL FAILED");
        Assert.Contains(texts, t => t.Text == "Alpha" && t.Classes.Contains("broken"));
    }
}
