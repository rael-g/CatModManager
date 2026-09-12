using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Core.Models;
using CatModManager.Capabilities;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.Services;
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

        var modsList = this.FindControl<ListBox>("ModsListBox");
        if (modsList != null)
            ListReorder.Attach(modsList, () => ModListReorderSource.For(DataContext));

        DataContextChanged += OnDataContextChanged;
        
        Closing += async (s, e) => {
            if (_isShuttingDown) return;
            if (DataContext is MainWindowViewModel vm)
            {
                e.Cancel = true;

                // Asked here, and not when switching profile, because this is the case where the
                // warning is true: shutdown cancels every transfer in flight and there is no
                // resume, so whatever was partly downloaded has to start over.
                if (vm.HasActiveDownloads)
                {
                    var confirm = new ConfirmDialog(
                        "Quit CatModManager?",
                        "Downloads still in progress will be cancelled, and start over next time.",
                        confirmLabel: "Quit", cancelLabel: "Stay", destructive: false);

                    if (!await confirm.ShowDialog<bool>(this)) return;
                }

                _isShuttingDown = true;

                // Show a status message if possible or just log
                vm.StatusMessage = "Shutting down safely...";

                await vm.Shutdown();

                // Now close for real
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

    /// <summary>
    /// Keeps the LOG tab on the newest line, unless the user has scrolled away from the bottom. The
    /// position is read before the row is added, while the extent still describes what was on screen
    /// when they stopped scrolling.
    /// </summary>
    private void FollowTheLogTail(MainWindowViewModel vm)
    {
        var list = this.FindControl<ListBox>("LogList");
        if (list == null) return;

        vm.LogTab.Displayed.CollectionChanged += (_, e) =>
        {
            if (e.Action != NotifyCollectionChangedAction.Add &&
                e.Action != NotifyCollectionChangedAction.Reset) return;

            var scroll = list.FindDescendantOfType<ScrollViewer>();
            if (scroll != null && scroll.Offset.Y < scroll.Extent.Height - scroll.Viewport.Height - 1)
                return;

            Dispatcher.UIThread.Post(
                () => list.FindDescendantOfType<ScrollViewer>()?.ScrollToEnd(),
                DispatcherPriority.Background);
        };
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        vm.RequestClearFocus += () => this.FocusManager?.Focus(null);

        FollowTheLogTail(vm);

        vm.Vfs.ConfirmSwitchingMount = async whatIsMounted =>
            await new ConfirmDialog(
                "Something else is mounted", whatIsMounted,
                confirmLabel: "Unmount it", destructive: false)
                .ShowDialog<bool>(this);

        vm.Vfs.ConfirmUnmountOnClose = async whatIsMounted =>
            // Both buttons name what they do. "Cancel" here reads as cancelling the close, which is
            // the one thing neither button does. The recommendation is which button is the loud one.
            await new ConfirmDialog(
                "Unmount before closing?", $"{whatIsMounted} is still mounted.",
                confirmLabel: "Unmount", cancelLabel: "Leave mounted", destructive: false)
                .ShowDialog<bool>(this);

        GitHubUpdateChecker.UpdateAvailable += (tag, url) =>
            _ = new UpdateDialog(tag, url).ShowDialog(this);

        // The update check runs at startup before the window exists; show dialog if it already fired.
        if (GitHubUpdateChecker.PendingUpdate is { } pending)
            _ = new UpdateDialog(pending.Tag, pending.Url).ShowDialog(this);

        vm.ProfileManager.ConfirmDelete = async profileName =>
        {
            var dialog = new ConfirmDialog($"Delete profile \"{profileName}\"?", "This cannot be undone.");
            return await dialog.ShowDialog<bool>(this);
        };

        // ConfirmProfileChange is deliberately left unset: switching profile does not interrupt a
        // download. A transfer runs on its own task holding its entry, which stays visible until it
        // finishes, so there is nothing to warn about.

        vm.ProfileManager.RequestRename = async currentName =>
            await TextInputDialog.ShowAsync(this, $"Rename profile \"{currentName}\"", currentName);

        vm.GameManager.RequestNewGame = method => method switch
        {
            GameAddMethod.Detect     => DetectGameAsync(vm),
            GameAddMethod.Executable => PickGameExecutableAsync(vm),
            GameAddMethod.Folder     => PickGameFolderAsync(),
            _                        => Task.FromResult<Game?>(null)
        };

        // Straight into the settings once it is added: the folders were guessed from the executable,
        // and this is the one moment the user is thinking about that game and can correct them.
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
            var dialog = new ConfirmDialog(
                $"Remove \"{game.DisplayName}\" from CatModManager?",
                $"Its {profileCount} profile(s) and its record of installed mods go with it.\n\n"
                + "By default nothing on disk is touched — the mods stay in their folder, and adding "
                + "the game back finds them again.",
                optionLabel: "Also delete its mods and downloads folders",
                confirmLabel: "Remove");

            if (!await dialog.ShowDialog<bool>(this)) return GameDeleteChoice.Cancel;

            return dialog.IsOptionChecked
                ? GameDeleteChoice.WithFiles
                : GameDeleteChoice.RecordOnly;
        };

        // Build plugin tabs whenever the collection changes or SelectedMod changes
        vm.PluginInspectorTabs.CollectionChanged += (_, _) => RebuildPluginTabs(vm);
        vm.ModList.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ModListViewModel.SelectedMod))
                UpdatePluginTabContents(vm);
        };

        // Sync multi-selection to SelectedMods
        var listBox = this.FindControl<ListBox>("ModsListBox");
        if (listBox != null)
        {
            listBox.SelectionChanged += (_, _) =>
                vm.ModList.SelectedMods = listBox.SelectedItems?.OfType<Mod>().ToList() ?? new System.Collections.Generic.List<Mod>();

            // Inject plugin-contributed context menu items before the menu opens
            if (listBox.ContextMenu != null)
            {
                listBox.ContextMenu.Opening += (_, _) => RebuildPluginContextMenuItems(vm, listBox.ContextMenu);
            }
        }

        // Initial build (in case plugins were loaded before the window)
        RebuildPluginTabs(vm);
        BuildPluginMenuActions(vm);
    }

    private const string PluginMenuTag = "PluginMenuAction";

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
                target = new MenuItem { Header = group.Menu, Tag = PluginMenuTag };
                menu.Items.Add(target);
            }
            else if (target.Items.Count > 0)
            {
                target.Items.Add(new Separator { Tag = PluginMenuTag });
            }

            var contributed = group.Actions.Select(a => (Action: a, Item: BuildMenuItem(vm, a))).ToList();
            foreach (var (_, item) in contributed) target.Items.Add(item);

            // Asked when the menu is about to open, not when it was built: "back up the saves" is
            // enabled by a game being open, and the menu is built at startup with none open.
            target.SubmenuOpened += (_, _) =>
            {
                foreach (var (action, item) in contributed) item.IsEnabled = action.IsEnabled;
            };
        }
    }

    private MenuItem BuildMenuItem(MainWindowViewModel vm, IMenuAction action)
    {
        var item = new MenuItem { Header = action.Label, Tag = PluginMenuTag };

        item.Click += async (_, _) =>
        {
            try
            {
                await action.ExecuteAsync();
            }
            catch (Exception ex)
            {
                vm.LogError($"Menu action '{action.Label}' failed", ex);
                vm.StatusMessage = $"ERROR: {ex.Message}";
            }
        };
        return item;
    }

    /// <summary>The header as the contribution spells it, without the underscore Avalonia reads.</summary>
    private static string StripAccessKey(string? header) => header?.Replace("_", "") ?? "";

    private const string PluginContextMenuTag = "PluginContextAction";

    private void RebuildPluginContextMenuItems(MainWindowViewModel vm, ContextMenu menu)
    {
        // Remove previously injected plugin items and separators (both are Controls with the tag)
        var toRemove = menu.Items.OfType<Control>()
            .Where(i => i.Tag?.ToString() == PluginContextMenuTag)
            .ToList();
        foreach (var item in toRemove) menu.Items.Remove(item);

        var pluginActions = vm.PluginModContextActions;
        if (pluginActions.Count == 0) return;

        IModInfo? modInfo = vm.ModList.SelectedMod != null ? new ModInfoAdapter(vm.ModList.SelectedMod) : null;

        bool addedSeparator = false;
        foreach (var action in pluginActions)
        {
            if (modInfo == null || !action.IsVisible(modInfo)) continue;
            if (!addedSeparator)
            {
                var sep = new Separator { Tag = PluginContextMenuTag };
                menu.Items.Add(sep);
                addedSeparator = true;
            }
            var captured = action;
            var capturedMod = modInfo;
            var item = new MenuItem { Header = captured.Label, Tag = PluginContextMenuTag };
            item.Click += async (_, _) =>
            {
                try
                {
                    var msg = await captured.ExecuteAsync(capturedMod);
                    if (!string.IsNullOrEmpty(msg)) vm.StatusMessage = msg;
                }
                catch (Exception ex)
                {
                    vm.LogError($"Plugin action '{captured.Label}' failed", ex);
                    vm.StatusMessage = $"ERROR: {ex.Message}";
                }
            };
            menu.Items.Add(item);
        }
    }

    /// <summary>
    /// Marks a tab as belonging to a plugin. The static tabs are declared in XAML and the plugin
    /// ones are appended here; telling them apart by a count means every tab added to the XAML has
    /// to remember to bump it, and forgetting makes a static tab get deleted as if it were a plugin.
    /// </summary>
    private const string PluginTabTag = "plugin-inspector-tab";

    private static List<TabItem> PluginTabsOf(TabControl tc) =>
        tc.Items.OfType<TabItem>().Where(t => (t.Tag as string) == PluginTabTag).ToList();

    private void RebuildPluginTabs(MainWindowViewModel vm)
    {
        var tc = this.FindControl<TabControl>("InspectorTabControl");
        if (tc == null) return;

        foreach (var stale in PluginTabsOf(tc)) tc.Items.Remove(stale);

        foreach (var tab in vm.PluginInspectorTabs)
        {
            tc.Items.Add(new TabItem
            {
                Tag     = PluginTabTag,
                Header  = tab.TabLabel,
                Content = tab.CreateView(vm.ModList.SelectedMod != null ? new ModInfoAdapter(vm.ModList.SelectedMod) : null)
            });
        }
    }

    private void UpdatePluginTabContents(MainWindowViewModel vm)
    {
        var tc = this.FindControl<TabControl>("InspectorTabControl");
        if (tc == null) return;

        var pluginTabItems = PluginTabsOf(tc);
        var pluginTabs     = vm.PluginInspectorTabs.ToList();
        IModInfo? modInfo  = vm.ModList.SelectedMod != null ? new ModInfoAdapter(vm.ModList.SelectedMod) : null;

        for (int i = 0; i < pluginTabItems.Count && i < pluginTabs.Count; i++)
            pluginTabItems[i].Content = pluginTabs[i].CreateView(modInfo);
    }

    private async void GameSettings_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.GameManager.CurrentGame is not { Id: > 0 }) return;

        await GameSettingsDialog.ShowAsync(this, vm);
    }

    /// <summary>
    /// Runs the store scan and turns the pick into an unsaved game, or returns null when the user
    /// closed it without choosing.
    /// </summary>
    private async Task<Game?> DetectGameAsync(MainWindowViewModel vm)
    {
        var dialogVm = new GameDetectionDialogViewModel(
            vm.GameConfig.GameDiscoveryService, vm.GameConfig.AvailableGameSupports);
        await new GameDetectionDialog(dialogVm).ShowDialog(this);

        if (dialogVm.Result is not { } result) return null;

        var game = new Game
        {
            DisplayName        = result.DisplayName,
            GameExecutablePath = result.ExecutablePath,
            BaseDataPath       = result.GameFolder,
            GameSupportId      = dialogVm.ResultMode?.GameId ?? "generic",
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
        var files = await GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select the game's executable",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Executables") { Patterns = new[] { "*.exe" } } }
        });
        if (files.Count < 1) return null;

        var game = new Game { GameExecutablePath = files[0].Path.LocalPath };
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
        var folders = await GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select the folder holding the game's files",
            AllowMultiple = false
        });
        if (folders.Count < 1) return null;

        var game = new Game { BaseDataPath = folders[0].Path.LocalPath };
        GameFolderDefaults.Fill(game);
        return game;
    }

    private async Task<IStorageFolder?> GetStartFolderAsync(string? preferredPath, string? fallbackPath = null)
    {
        var topLevel = GetTopLevel(this);
        if (topLevel == null) return null;
        foreach (var path in new[] { preferredPath, fallbackPath })
        {
            if (!string.IsNullOrEmpty(path) && System.IO.Directory.Exists(path))
                return await topLevel.StorageProvider.TryGetFolderFromPathAsync(path);
        }
        return null;
    }


    /// <summary>
    /// Archive and folder are separate menu entries rather than one picker falling back to the
    /// other. The fallback made cancelling the file dialog open a folder dialog, so backing out of
    /// "add a mod" took two dismissals and looked like the app had ignored the first one.
    /// </summary>
    private async void AddModFromArchive_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var files = await GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Mod Archive",
            AllowMultiple = true,
            SuggestedStartLocation = await GetStartFolderAsync(vm.GameConfig.DownloadsFolderPath),
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Mod Archives") { Patterns = new[] { "*.zip", "*.7z", "*.rar", "*.tar" } },
                new FilePickerFileType("All Files")    { Patterns = new[] { "*.*" } }
            }
        });

        foreach (var file in files)
            await vm.AddModCommand.ExecuteAsync(file.Path.LocalPath);
    }

    private async void AddModFromFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var folders = await GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Mod Folder",
            AllowMultiple = false,
            SuggestedStartLocation = await GetStartFolderAsync(vm.GameConfig.DownloadsFolderPath)
        });

        if (folders.Count >= 1)
            await vm.AddModCommand.ExecuteAsync(folders[0].Path.LocalPath);
    }

    private async void ChangeMountPoint_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var selectedMod = vm.ModList.SelectedMod;
        if (selectedMod == null) return;

        var mountPoints = vm.GameConfig.EffectiveMountPoints;
        if (mountPoints.Count <= 1) return; // nothing to change to

        string? chosen = await MountPointPickerDialog.ShowAsync(this, mountPoints, selectedMod.MountPointId);
        if (chosen == null) return;   // dismissed

        vm.AssignMountPointToSelectedMod(chosen);
    }

    private void OpenMountPointFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (sender is not Button btn || btn.Tag is not CatModManager.Core.Models.MountPointDef mp) return;

        _ = vm.OpenFolder(mp.ResolveAbsolute(vm.GameConfig.BaseFolderPath));
    }

    /// <summary>
    /// Opened from the code-behind rather than through a command: showing a window needs an owner,
    /// and the view model has no business knowing about one. Every other dialog here works the same.
    /// </summary>
    private async void BrowsePlugins_Click(object sender, RoutedEventArgs e)
    {
        if ((DataContext as MainWindowViewModel)?.PluginBrowser is not { } vm) return;

        await new PluginBrowserWindow(vm).ShowDialog(this);

        // Installing or removing a plugin only takes effect on restart, but the installed list is
        // shared state — re-read it so reopening the window does not show a stale snapshot.
        vm.RefreshInstalledPlugins();
    }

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

    /// <summary>Fills the selected tool's command from a file dialog, for the tools that are files.</summary>
    private async void BrowseTool_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var files = await GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Tool Executable",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Executables") { Patterns = new[] { "*.exe" } },
                new FilePickerFileType("All Files")   { Patterns = new[] { "*.*"   } }
            }
        });
        if (files.Count >= 1)
            vm.Tools.SetExecutable(files[0].Path.LocalPath);
    }

    /// <summary>
    /// A field in the tool editor was left, or the checkbox toggled. The bindings already wrote the
    /// value into the tool — this is what persists it, and clears any stale launch error.
    /// </summary>
    private void ToolField_Changed(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.Tools.NotifyEdited();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
}
