using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Ui.ViewModels;

public partial class ModInspectorViewModel : ViewModelBase
{
    private readonly ILogService _logService;

    /// <summary>Called by the host to push error messages to the status bar.</summary>
    public Action<string>? SetStatusMessage { get; set; }

    [ObservableProperty] private int _selectedTab = 0;

    /// <summary>
    /// The mod's folder as a tree, held in a collection because that is what a TreeView binds to.
    /// Empty until a mod is on screen.
    /// </summary>
    [ObservableProperty] private ObservableCollection<ModFileNode> _files = new();

    /// <summary>
    /// Whether the mod on screen is the one CMM captures into. The Files tab shows what it kept; what
    /// was ignored left no file to show, so the rules behind both live one click away.
    /// </summary>
    [ObservableProperty] private bool _isOverwriteSelected;

    /// <summary>Opens the recorded decisions. Wired by the window.</summary>
    public Func<Task>? ManageDecisions { get; set; }

    /// <summary>
    /// The two ways out of the capture folder, taking the mod and the entry's path inside it. Wired
    /// by the host, which is what knows the mods folder, the game folder and the installation.
    /// </summary>
    public Func<Mod, string, Task>? Promote               { get; set; }
    public Func<Mod, string, Task>? ReturnToOrigin        { get; set; }

    [RelayCommand]
    private async Task ManageRecordedDecisions()
    {
        if (ManageDecisions != null) await ManageDecisions();
    }

    [RelayCommand]
    private async Task PromoteToMod(ModFileNode node)
    {
        if (Promote != null && PathOf(node) is { } rel) await Promote(Mod!, rel);
    }

    [RelayCommand]
    private async Task SendBackToGameFolder(ModFileNode node)
    {
        if (ReturnToOrigin != null && PathOf(node) is { } rel) await ReturnToOrigin(Mod!, rel);
    }

    /// <summary>
    /// Where an entry sits inside the mod, or null when there is nothing to act on — the root is the
    /// mod folder itself, and moving it out of itself means nothing.
    /// </summary>
    private string? PathOf(ModFileNode node) =>
        Mod == null || node.ModPath.Length == 0 ? null : node.ModPath;

    /// <summary>Re-reads the mod folder after something was taken out of it.</summary>
    public void Refresh()
    {
        if (Mod != null) LoadFiles(Mod);
    }

    /// <summary>
    /// What the inspector is showing. Its own, not the mod list's: a capture folder is never in that
    /// list, and a screen that cannot reach the inspector is a screen whose rows cannot be read.
    /// </summary>
    [ObservableProperty] private Mod? _mod;

    /// <summary>The groups the shown mod is in, and the way to change them.</summary>
    public ModGroupsEditorViewModel Groups { get; } = new();

    public ModInspectorViewModel(ILogService logService) => _logService = logService;

    /// <summary>Points the inspector at a mod. Called by whichever screen the user clicked in.</summary>
    public void Show(Mod? mod)
    {
        Mod                 = mod;
        IsOverwriteSelected = mod?.IsOverwrite ?? false;
        Groups.Show(mod);
        Files.Clear();
        if (mod != null) LoadFiles(mod);
    }

    public const string FilesTabId = "cmm.files";

    /// <summary>
    /// Where a tab id sits in the strip on screen, set by whoever owns the strip. Plugins register
    /// tabs too, so the position is not knowable here. Unset, no tab resolves.
    /// </summary>
    public Func<string, int>? IndexOfTab { get; set; }

    partial void OnSelectedTabChanged(int value)
    {
        if (IndexOfTab?.Invoke(FilesTabId) != value) return;
        if (Mod != null && Files.Count == 0)
            LoadFiles(Mod);
    }

    /// <summary>
    /// Who disputes the selected mod's files. Wired by the host, which is what knows the whole mod
    /// list. Unset, the tree shows the files and says nothing about overrides.
    /// </summary>
    public ModConflictIndex? Conflicts { get; set; }

    private void LoadFiles(Mod mod)
    {
        try
        {
            Files.Clear();

            var root = ModFileNode.Of(mod);
            Files.Add(root);

            _ = MarkConflictsAsync(mod, root);
        }
        catch (Exception ex)
        {
            _logService.LogError("Failed to list mod files", ex);
            SetStatusMessage?.Invoke($"ERROR: {ex.Message}");
        }
    }

    /// <summary>
    /// The files arrive before the overrides do, because listing one folder is cheap and comparing
    /// every mod against every other one is not. A tree the user has already moved on from gets
    /// marked anyway — it is off screen and nobody is left holding it.
    /// </summary>
    private async Task MarkConflictsAsync(Mod mod, ModFileNode root)
    {
        if (Conflicts == null) return;

        try { root.Mark(await Conflicts.ForAsync(mod)); }
        catch (Exception ex) { _logService.LogError("Failed to read the conflict report", ex); }
    }
}
