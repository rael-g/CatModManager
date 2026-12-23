using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Core.Models;
using CatModManager.Capabilities;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Theme;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.Services;
using CatModManager.Ui.Views.Inspector;
using CatModManager.Ui.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace CatModManager.Ui.Views;

public partial class MainWindow : Window
{
    private bool _isShuttingDown;

    public MainWindow()
    {
        InitializeComponent();

        DataContextChanged += OnDataContextChanged;
        
        Closing += async (s, e) => {
            if (_isShuttingDown) return;
            if (DataContext is MainWindowViewModel vm)
            {
                e.Cancel = true;

                if (vm.HasActiveDownloads)
                {
                    if (!await CmmAsk.ConfirmAsync(this,
                            "Quit CatModManager?",
                            "Downloads still in progress will be cancelled, and start over next time.",
                            confirmLabel: "Quit", cancelLabel: "Stay", destructive: false))
                        return;
                }

                _isShuttingDown = true;

                vm.StatusMessage = "Shutting down safely...";

                await vm.Shutdown();

                Close();
            }
        };
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            this.BeginMoveDrag(e);
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        vm.RequestClearFocus += () => this.FocusManager?.Focus(null);


        vm.Vfs.ConfirmSwitchingMount = whatIsMounted =>
            CmmAsk.ConfirmAsync(this, "Something else is mounted", whatIsMounted,
                                confirmLabel: "Unmount it", destructive: false);

        vm.Vfs.ConfirmUnmountOnClose = whatIsMounted =>
            CmmAsk.ConfirmAsync(this, "Unmount before closing?", $"{whatIsMounted} is still mounted.",
                                confirmLabel: "Unmount", cancelLabel: "Leave mounted",
                                destructive: false);

        GitHubUpdateChecker.UpdateAvailable += (tag, url) => _ = OfferUpdateAsync(tag, url);

        if (GitHubUpdateChecker.PendingUpdate is { } pending)
            _ = OfferUpdateAsync(pending.Tag, pending.Url);

        vm.ProfileManager.ConfirmDelete = profileName =>
            CmmAsk.ConfirmAsync(this, $"Delete profile \"{profileName}\"?", "This cannot be undone.");


        vm.ProfileManager.RequestRename = currentName =>
            CmmAsk.ForTextAsync(this, $"Rename profile \"{currentName}\"", currentName);

        vm.ModList.RequestGroupName = currentName =>
            CmmAsk.ForTextAsync(this, $"Rename group \"{currentName}\"", currentName);

        vm.ModList.ConfirmGroupRemoval = (groupName, modCount) =>
            CmmAsk.ConfirmAsync(this, $"Dissolve group \"{groupName}\"?",
                $"{modCount} mod(s) leave the group. Nothing is uninstalled.",
                confirmLabel: "Dissolve");

        vm.ConfirmModRemoval = mods => CmmAsk.ConfirmAsync(this,
            mods.Count == 1 ? $"Uninstall \"{mods[0].Name}\"?" : $"Uninstall {mods.Count} mods?",
            mods.Count == 1
                ? "Its folder is deleted. This cannot be undone."
                : $"{mods.Count} mod folders are deleted. This cannot be undone.",
            confirmLabel: "Uninstall", destructive: true);

        vm.GameManager.RequestNewGame = method => method switch
        {
            GameAddMethod.Detect     => DetectGameAsync(vm),
            GameAddMethod.Executable => PickGameExecutableAsync(vm),
            GameAddMethod.Folder     => PickGameFolderAsync(),
            _                        => Task.FromResult<Game?>(null)
        };

        vm.GameManager.GameAdded = async () => await GameSettingsDialog.ShowAsync(this, vm);

        vm.Installer.AskInstallLayout = request => InstallLayoutDialog.AskAsync(this, request);

        vm.Vfs.ReviewAppearedFiles = request => OverwriteReviewDialog.ShowAsync(this, request);

        // What a session that never unmounted left in the game folder was found at startup and held,
        // because the answers belong to a game and no game was open yet. Asked from here rather than
        // from the initial load: the question is a dialog, a dialog needs this window, and a view
        // model that reaches for the UI thread to get one hangs wherever that thread is not being
        // pumped — which is every headless test that awaits the load.
        _ = vm.InitialLoadTask.ContinueWith(
            _ => vm.Vfs.ReviewWhatAppearedAsync(),
            TaskScheduler.FromCurrentSynchronizationContext());

        vm.Inspector.ManageDecisions = () => vm.FileDecisions is { } memory && vm.CurrentGameId > 0
            ? DecisionManagerDialog.ShowAsync(this, vm.CurrentGameId, memory)
            : Task.CompletedTask;

        vm.GameManager.ConfirmDelete = async (game, profileCount) =>
        {
            var (remove, withFiles) = await CmmAsk.ConfirmWithOptionAsync(this,
                $"Remove \"{game.DisplayName}\" from CatModManager?",
                $"Its {profileCount} profile(s) and its record of installed mods go with it.\n\n"
                + "By default nothing on disk is touched — the mods stay in their folder, and adding "
                + "the game back finds them again.",
                optionLabel: "Also delete its mods and downloads folders",
                confirmLabel: "Remove");

            if (!remove) return GameDeleteChoice.Cancel;

            return withFiles ? GameDeleteChoice.WithFiles : GameDeleteChoice.RecordOnly;
        };

        vm.Inspector.IndexOfTab = id => IndexOfVisibleTab(vm, id);

        vm.WorkspaceTabs.CollectionChanged += (_, _) => RebuildWorkspaceTabs(vm);
        RebuildWorkspaceTabs(vm);

        vm.InspectorTabs.CollectionChanged += (_, _) => RebuildInspectorTabs(vm);
        vm.ModList.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ModListViewModel.SelectedMod))
                RebuildInspectorTabs(vm);
        };

        RebuildInspectorTabs(vm);
        ShowModActions(vm);
        BuildPluginMenuActions(vm);
    }

    private Action _refreshModMenu = static () => { };
    private bool   _modActionsAreStale;

    /// <summary>
    /// Keeps the Mod menu and the buttons shown for a multiple selection filled with the registered
    /// mod actions.
    /// </summary>
    private void ShowModActions(MainWindowViewModel vm)
    {
        if (this.FindControl<MenuItem>("ModMenu") is not { } menu) return;
        if (this.FindControl<StackPanel>("SelectionActions") is not { } buttons) return;

        menu.SubmenuOpened += (_, _) => _refreshModMenu();

        vm.ModList.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ModListViewModel.SelectedMod)
                                  or nameof(ModListViewModel.HasManySelected)
                                  or nameof(ModListViewModel.GroupsInUse)) FillSoon();
        };
        vm.Inspector.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ModInspectorViewModel.Mod)) FillSoon();
        };

        Fill();

        // An action changes the selection while the menu item that ran it is still closing its menu,
        // and an item taken out of the tree by then leaves the menu open.
        void FillSoon()
        {
            if (_modActionsAreStale) return;
            _modActionsAreStale = true;
            Dispatcher.UIThread.Post(Fill);
        }

        void Fill()
        {
            _modActionsAreStale = false;
            var entries = ModActionEntries.For(vm);
            _refreshModMenu = ContributedMenuHost.Fill(vm, menu, entries, source: "mod-actions");
            ContributedMenuHost.FillButtons(vm, buttons, vm.ModList.HasManySelected ? entries : []);
        }
    }

    /// <summary>
    /// Rebuilds the workspace strip from the registered screens. Unlike the inspector's, none of
    /// these depends on what is selected, so this runs when the set of them changes and not again.
    /// </summary>
    private void RebuildWorkspaceTabs(MainWindowViewModel vm)
    {
        var tc = this.FindControl<TabControl>("WorkspaceTabControl");
        if (tc == null) return;

        int selected = tc.SelectedIndex;

        foreach (var stale in tc.Items.OfType<TabItem>()) stale.Content = null;
        tc.Items.Clear();

        foreach (var tab in vm.WorkspaceTabs)
            if (tab.CreateView() is Control view)
                tc.Items.Add(new TabItem { Header = tab.TabLabel, Content = view });

        if (selected >= 0 && selected < tc.Items.Count) tc.SelectedIndex = selected;
    }

    /// <summary>
    /// Puts the contributed entries in the top menu: inside the menu they named when it already
    /// exists, behind a separator so it is clear where ours end, and in a menu of their own when the
    /// name is new.
    /// </summary>
    private void BuildPluginMenuActions(MainWindowViewModel vm)
    {
        var menu = this.FindControl<Menu>("TopMenu");
        if (menu == null) return;

        foreach (var group in vm.PluginMenuGroups)
        {
            var target = menu.Items.OfType<MenuItem>()
                .FirstOrDefault(m => StripAccessKey(m.Header as string) == group.Menu);

            if (target == null)
            {
                target = new MenuItem { Header = group.Menu };
                menu.Items.Add(target);
            }

            var entries = group.Actions
                .Select(a => new MenuEntry(a.Label, () => a.IsEnabled, a.ExecuteAsync))
                .ToList();

            var refresh = ContributedMenuHost.Fill(vm, target, entries);
            target.SubmenuOpened += (_, _) => refresh();
        }
    }

    /// <summary>The header as the contribution spells it, without the underscore Avalonia reads.</summary>
    private static string StripAccessKey(string? header) => header?.Replace("_", "") ?? "";

    /// <summary>
    /// The position of a tab id among the tabs actually on screen, or -1 when it is not one of them.
    /// A hidden tab takes no slot, so this has to skip the same ones the strip does.
    /// </summary>
    private static int IndexOfVisibleTab(MainWindowViewModel vm, string tabId)
    {
        IModInfo? modInfo = vm.ModList.SelectedMod;

        int index = 0;
        foreach (var tab in vm.InspectorTabs)
        {
            if (!tab.IsVisible(modInfo)) continue;
            if (tab.TabId == tabId) return index;
            index++;
        }
        return -1;
    }

    /// <summary>
    /// Rebuilds the inspector strip from the registered tabs, dropping the ones that say they do not
    /// apply to the selection. The whole strip is rebuilt rather than patched: a tab appearing or
    /// disappearing moves the ones after it, and there is nothing here worth the bookkeeping to keep.
    /// </summary>
    private void RebuildInspectorTabs(MainWindowViewModel vm)
    {
        var tc = this.FindControl<TabControl>("InspectorTabControl");
        if (tc == null) return;

        IModInfo? modInfo = vm.ModList.SelectedMod;
        int selected = tc.SelectedIndex;

        // Detached one by one first: a cached view still held by the old TabItem cannot be given a
        // new parent, and clearing the collection alone does not let go of the selected one.
        foreach (var stale in tc.Items.OfType<TabItem>()) stale.Content = null;
        tc.Items.Clear();

        foreach (var tab in vm.InspectorTabs)
        {
            if (!tab.IsVisible(modInfo)) continue;

            var view = tab.CreateView(modInfo) as Control;
            if (view == null) continue;

            FillContributedSections(vm, tab.TabId, view, modInfo);

            tc.Items.Add(new TabItem
            {
                Header  = tab.TabLabel,
                Content = view
            });
        }

        if (selected >= 0 && selected < tc.Items.Count) tc.SelectedIndex = selected;
    }

    /// <summary>
    /// Puts the blocks that named this tab into the room it opened for them. A section whose view
    /// fails to build is dropped with a line in the log: a plugin must not be able to empty the
    /// inspector.
    /// </summary>
    private static void FillContributedSections(MainWindowViewModel vm, string tabId, Control view, IModInfo? mod)
    {
        var views = new List<Control>();

        foreach (var section in vm.InspectorSections)
        {
            if (section.TabId != tabId) continue;

            try
            {
                if (!section.IsVisible(mod)) continue;
                if (section.CreateView(mod) is Control built) views.Add(built);
            }
            catch (Exception ex)
            {
                vm.LogError($"Inspector section '{section.SectionId}' failed", ex);
            }
        }

        ContributedSections.Fill(view, views);
    }

    private void GameSettings_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.GameManager.CurrentGame is not { Id: > 0 }) return;

        await GameSettingsDialog.ShowAsync(this, vm);
    });

    /// <summary>
    /// Runs the store scan and turns the pick into an unsaved game, or returns null when the user
    /// closed it without choosing.
    /// </summary>
    private async Task<Game?> DetectGameAsync(MainWindowViewModel vm)
    {
        var dialogVm = new GameDetectionDialogViewModel(
            vm.GameConfig.GameDiscoveryService, vm.GameConfig.AvailableGameSupports, vm.ConfigService);
        await new GameDetectionDialog(dialogVm).ShowDialog(this);

        if (dialogVm.Result is not { } result) return null;

        var game = new Game
        {
            DisplayName        = result.DisplayName,
            GameExecutablePath = result.ExecutablePath,
            BaseDataPath       = result.GameFolder,
            GameSupportId      = dialogVm.ResultMode?.GameId ?? "generic",
            WinePrefixPath     = result.WinePrefix ?? "",
        };
        GameFolderDefaults.Fill(game);
        return game;
    }

    /// <summary>
    /// The fallback for a game no store knows about: pick the executable, and everything else
    /// follows from it. This is the plain case the application is built around, not a lesser one.
    /// </summary>
    private async Task<Game?> PickGameExecutableAsync(MainWindowViewModel vm)
    {
        if (await CmmPick.FileAsync(this, "Select the game's executable", [CmmPick.Executables])
            is not { } picked) return null;

        var game = new Game { GameExecutablePath = picked };
        game.GameSupportId = vm.GameConfig.DetectSupportId(game.GameExecutablePath);
        GameFolderDefaults.Fill(game);
        return game;
    }

    /// <summary>
    /// The route for a game that has no executable of its own to pick — an emulated one, where what
    /// the user manages is the folder the game's files live in and the emulator is somewhere else
    /// entirely. The launch line stays empty, which is honest: CMM cannot start this one, and the
    /// user launches it from their frontend.
    /// </summary>
    private async Task<Game?> PickGameFolderAsync()
    {
        if (await CmmPick.FolderAsync(this, "Select the folder holding the game's files")
            is not { } picked) return null;

        var game = new Game { BaseDataPath = picked };
        GameFolderDefaults.Fill(game);
        return game;
    }

    private void AddModFromArchive_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await WorkspaceActions.AddModFromArchiveAsync(this, vm);
    });

    private void AddModFromFolder_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await WorkspaceActions.AddModFromFolderAsync(this, vm);
    });

    private void BrowsePlugins_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is MainWindowViewModel vm) await WorkspaceActions.BrowsePluginsAsync(this, vm);
    });

    /// <summary>
    /// Adds an empty tool for the editor to fill in, rather than opening a file dialog.
    ///
    /// A tool is not always a file: on Linux one usually has to be started through something else —
    /// "steam" with a rungameid argument, or a wine invocation. A picker can only name a file, which
    /// cannot express that, and it is also where arguments and "mount first" are set.
    /// </summary>
    private void AddTool_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.Tools.AddBlankTool();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private async Task OfferUpdateAsync(string latestTag, string downloadUrl)
    {
        bool download = await CmmAsk.ConfirmAsync(this,
            $"A new version is available: {latestTag}",
            "Click Download to open the release page and get the latest version.",
            confirmLabel: "Download", cancelLabel: "Later", destructive: false,
            windowTitle: "Update Available");

        if (download) DesktopOpen.Try(downloadUrl);
    }
}
