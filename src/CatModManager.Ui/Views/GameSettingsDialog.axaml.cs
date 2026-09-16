using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Theme;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Ui.Views;

/// <summary>
/// Everything that describes one installation: where it is, which game mode applies, how it is
/// launched, and the folders mods can be mounted into.
///
/// A dialog rather than part of the window: it is filled in once when the game is added and
/// revisited rarely, while the sidebar is for what is used all the time — which game, which
/// profile, add a mod, mount, launch.
///
/// It is an editing session over the open game: saving is held off for as long as the dialog is up,
/// and the values are committed by Save or put back by Cancel.
///
/// One commit point for every field. A setter that writes as it is typed costs a Cancel that can
/// undo nothing, and each field then needs its own deferral and its own rollback.
/// </summary>
public partial class GameSettingsDialog : Window
{
    private readonly IDisposable?                _held;
    private readonly GameConfigViewModel.Snapshot? _opened;

    /// <summary>Cleared by Save. A window closed any other way — Cancel, Escape, the X — reverts.</summary>
    private bool _committed;

    public GameSettingsDialog() : this(null) { }

    public GameSettingsDialog(MainWindowViewModel? vm)
    {
        InitializeComponent();

        if (vm != null)
        {
            DataContext = vm;

            // Taken before the bindings can touch anything, and held for the whole session: the
            // field setters still call Save, and this is what makes those calls no-ops.
            _opened = vm.GameConfig.TakeSnapshot();
            _held   = vm.GameConfig.SuppressSaving();
        }

        this.FindControl<Button>("SaveBtn")!.Click   += async (_, _) => await CommitAsync();
        this.FindControl<Button>("CancelBtn")!.Click += (_, _) => Close();

        Closing += (_, _) => { if (!_committed) Revert(); };
    }

    /// <summary>Opens the settings for the game that is currently open.</summary>
    public static Task ShowAsync(Window owner, MainWindowViewModel vm)
        => new GameSettingsDialog(vm).ShowDialog(owner);

    /// <summary>
    /// Writes the session down: the fields, then the two changes that do more than set a value.
    ///
    /// The mods folder is handled before anything is persisted because the user can still refuse it,
    /// and refusing has to leave the folder as it was rather than half-applied.
    /// </summary>
    private async Task CommitAsync()
    {
        if (DataContext is not MainWindowViewModel vm || _opened is not { } opened) { Close(); return; }

        string? chosenModsFolder = vm.GameConfig.ModsFolderPath;
        bool modsFolderMoved = !string.Equals(chosenModsFolder, opened.ModsFolderPath, StringComparison.Ordinal);
        bool executableMoved = !string.Equals(vm.GameConfig.GameExecutablePath, opened.GameExecutablePath,
                                              StringComparison.Ordinal);

        ModReconcileResult? scan = null;
        if (modsFolderMoved)
        {
            // Pointing somewhere else invalidates every path in the list at once, so the scan is
            // shown before it is applied. No file is touched either way — only the list changes.
            scan = await vm.ScanModsFolderAsync(chosenModsFolder);
            if (scan is not { } proposed) { vm.GameConfig.ModsFolderPath = opened.ModsFolderPath; modsFolderMoved = false; }
            else if (proposed.Added.Count > 0 || proposed.Removed.Count > 0)
            {
                bool confirmed = await CmmAsk.ConfirmAsync(this,
                    "Adopt this mods folder?",
                    $"{proposed.Removed.Count} mod(s) will be dropped from the list because they are not in "
                    + $"this folder, and {proposed.Added.Count} found there will be added, disabled.\n\n"
                    + "No files are moved or deleted — only the list changes.",
                    confirmLabel: "Adopt", destructive: false);

                if (!confirmed)
                {
                    // Only this field goes back. Refusing the folder is not refusing the edit.
                    vm.GameConfig.ModsFolderPath = opened.ModsFolderPath;
                    scan = null;
                    modsFolderMoved = false;
                }
            }
        }

        _committed = true;
        _held?.Dispose();

        ApplyName(vm);
        vm.GameConfig.SaveGame?.Invoke();

        if (scan is { } accepted) vm.ApplyModFolderScan(accepted);

        // Picking the executable is what fills the three folders, so this is the moment the game
        // first knows where its mods are — and the moment they can appear in the list.
        if (executableMoved && !modsFolderMoved) await vm.AdoptGameFoldersAsync();

        Close();
    }

    /// <summary>
    /// Undoes the session. Still under suppression, so putting the values back does not itself write
    /// anything — and the game on disk is untouched, because nothing was written in the first place.
    /// </summary>
    private void Revert()
    {
        if (DataContext is MainWindowViewModel vm && _opened is { } opened) vm.GameConfig.Restore(opened);
        _held?.Dispose();
    }

    /// <summary>
    /// The rename, applied once at the end rather than as it is typed — eight rewrites of the row,
    /// and eight reshuffles of the game list, while someone types "Skyrim SE".
    /// </summary>
    private void ApplyName(MainWindowViewModel vm)
    {
        var typed = this.FindControl<TextBox>("GameNameBox")?.Text;
        if (!string.IsNullOrWhiteSpace(typed)) vm.GameManager.RenameGameCommand.Execute(typed);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    // ── Folder pickers ────────────────────────────────────────────────────────

    private void SelectGame_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var startDir = !string.IsNullOrEmpty(vm.GameConfig.GameExecutablePath)
            ? Path.GetDirectoryName(vm.GameConfig.GameExecutablePath) : vm.GameConfig.BaseFolderPath;

        if (await CmmPick.FileAsync(this, "Select Game Executable", [CmmPick.Executables], startDir)
            is not { } picked) return;

        // Only the field. Adopting the folders it implies is part of Save, so that cancelling after
        // browsing around leaves the game exactly as it was found.
        vm.GameConfig.GameExecutablePath = picked;
    });

    private void SelectBaseFolder_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (await CmmPick.FolderAsync(this, "Select Base Game Folder", vm.GameConfig.BaseFolderPath)
            is { } picked)
            vm.GameConfig.BaseFolderPath = picked;
    });

    private void SelectFolder_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (await CmmPick.FolderAsync(this, "Select Mods Folder",
                vm.GameConfig.ModsFolderPath, vm.GameConfig.BaseFolderPath) is not { } picked) return;

        // Just the field: the scan, its confirmation and its rollback belong to the dialog's Save
        // and Cancel, not to one picker.
        vm.GameConfig.ModsFolderPath = picked;
    });

    private void SelectWinePrefix_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (await CmmPick.FolderAsync(this, "Select Wine Prefix (the folder holding drive_c)",
                vm.GameConfig.WinePrefixPath, vm.GameConfig.BaseFolderPath) is { } picked)
            vm.GameConfig.WinePrefixPath = picked;
    });

    private void SelectDownloadsFolder_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (await CmmPick.FolderAsync(this, "Select Downloads Folder",
                vm.GameConfig.DownloadsFolderPath, vm.GameConfig.BaseFolderPath) is { } picked)
            vm.GameConfig.DownloadsFolderPath = picked;
    });

    // ── Mount points ──────────────────────────────────────────────────────────

    private void AddMountPoint_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;

        var result = await MountPointEditorDialog.ShowAsync(this, "", "", vm.GameConfig.BaseFolderPath);
        if (!result.HasValue) return;
        if (!await AcceptsMods(vm, result.Value.Path)) return;

        vm.GameConfig.AddUserMountPoint(result.Value.Name, result.Value.Path);
    });

    /// <summary>
    /// Whether mods can be mounted at this path, telling the user when they cannot.
    ///
    /// Deploying across filesystems falls back to copying, and a copy shares no inode — which is how
    /// CMM recognises what it mounted. Without that, an edit made to a deployed file is lost at
    /// unmount and a copied file cannot be told from one that was always there, so this is refused
    /// rather than warned about. Refusing here is the only place the user can still act on it.
    /// </summary>
    private async Task<bool> AcceptsMods(MainWindowViewModel vm, string path)
    {
        var target = new MountPointDef("", "", path).ResolveAbsolute(vm.GameConfig.BaseFolderPath);
        if (Hardlinks.CanLinkBetween(vm.GameConfig.ModsFolderPath, target)) return true;

        await CmmAsk.TellAsync(this, "That folder is on another filesystem",
            $"Mods live in '{vm.GameConfig.ModsFolderPath}' and this points at '{target}'. " +
            "Mounting between the two would copy every file instead of linking it, and CMM would " +
            "no longer recognise what it deployed.\n\n" +
            "Move the mod folder onto the same filesystem as the game.");

        return false;
    }

    private void EditMountPoint_Click(object sender, RoutedEventArgs e) => CmmHandler.Run(async () =>
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (sender is not Button btn || btn.Tag is not MountPointDef mp) return;

        var result = await MountPointEditorDialog.ShowAsync(this, mp.Name, mp.Path, vm.GameConfig.BaseFolderPath);
        if (!result.HasValue) return;
        if (!await AcceptsMods(vm, result.Value.Path)) return;

        if (mp.IsGameDefined)
        {
            // Game-defined: store a path override (the name stays the game definition's).
            vm.GameConfig.OverrideGameDefinedMountPointPath(mp.Id, mp.Name, result.Value.Path);
        }
        else
        {
            mp.Name = result.Value.Name;
            mp.Path = result.Value.Path;
            vm.GameConfig.NotifyMountPointsChanged();
        }
    });

    private void OpenMountPointFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (sender is not Button btn || btn.Tag is not MountPointDef mp) return;

        _ = vm.OpenFolder(mp.ResolveAbsolute(vm.GameConfig.BaseFolderPath));
    }
}
