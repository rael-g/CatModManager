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
    [ObservableProperty] private string _currentFolderPath = "";
    [ObservableProperty] private ObservableCollection<ModFileItem> _files = new();

    /// <summary>
    /// Whether the mod on screen is the one CMM captures into. The Files tab shows what it kept; what
    /// was discarded left no file to show, so the rules behind both live one click away.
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
    private async Task PromoteToMod(ModFileItem item)
    {
        if (Promote != null && PathOf(item) is { } rel) await Promote(_currentMod!, rel);
    }

    [RelayCommand]
    private async Task SendBackToGameFolder(ModFileItem item)
    {
        if (ReturnToOrigin != null && PathOf(item) is { } rel) await ReturnToOrigin(_currentMod!, rel);
    }

    /// <summary>Where an entry on screen sits inside the mod, or null when it is the way back up.</summary>
    private string? PathOf(ModFileItem item) =>
        _currentMod == null || item.Name == ".."
            ? null
            : string.IsNullOrEmpty(CurrentFolderPath) ? item.Name : Path.Combine(CurrentFolderPath, item.Name);

    /// <summary>
    /// Re-reads the folder on screen after something was taken out of it, climbing out of it first
    /// if taking that something away is what emptied it.
    /// </summary>
    public void Refresh()
    {
        if (_currentMod == null) return;

        string rel = CurrentFolderPath;
        while (rel.Length > 0 && !Directory.Exists(Path.Combine(_currentMod.ModRootPath, rel)))
            rel = Path.GetDirectoryName(rel) ?? "";

        LoadFiles(_currentMod, rel);
    }

    private Mod? _currentMod;

    public ModInspectorViewModel(ILogService logService) => _logService = logService;

    /// <summary>Called by ModListViewModel (via event) when SelectedMod changes.</summary>
    public void OnModChanged(Mod? mod)
    {
        _currentMod      = mod;
        IsOverwriteSelected = mod?.IsOverwrite ?? false;
        CurrentFolderPath = "";
        Files.Clear();
        if (mod != null) LoadFiles(mod, "");
    }

    partial void OnSelectedTabChanged(int value)
    {
        if (value == 1 && _currentMod != null && Files.Count == 0)
            LoadFiles(_currentMod, CurrentFolderPath);
    }

    // ── Commands ──────────────────────────────────────────────────────────────

    [RelayCommand] private void SwitchToInfo()  => SelectedTab = 0;

    [RelayCommand]
    private void SwitchToFiles()
    {
        SelectedTab = 1;
        if (_currentMod != null && Files.Count == 0)
            LoadFiles(_currentMod, CurrentFolderPath);
    }

    [RelayCommand]
    private void NavigateInto(ModFileItem item)
    {
        if (!item.IsDirectory || _currentMod == null) return;
        if (item.Name == "..") { NavigateUp(); return; }
        string rel = string.IsNullOrEmpty(CurrentFolderPath)
            ? item.Name
            : Path.Combine(CurrentFolderPath, item.Name);
        LoadFiles(_currentMod, rel);
    }

    [RelayCommand]
    private void NavigateUp()
    {
        if (string.IsNullOrEmpty(CurrentFolderPath) || _currentMod == null) return;
        LoadFiles(_currentMod, Path.GetDirectoryName(CurrentFolderPath) ?? "");
    }

    // ── Internal ──────────────────────────────────────────────────────────────

    private void LoadFiles(Mod mod, string relativePath)
    {
        try
        {
            CurrentFolderPath = relativePath;
            Files.Clear();
            string fullPath = Path.Combine(mod.ModRootPath, relativePath);
            if (!Directory.Exists(fullPath)) return;

            if (!string.IsNullOrEmpty(relativePath))
                Files.Add(new ModFileItem("..", true, 0));
            foreach (var d in Directory.GetDirectories(fullPath).OrderBy(x => x))
                Files.Add(new ModFileItem(Path.GetFileName(d), true, 0));
            foreach (var f in Directory.GetFiles(fullPath).OrderBy(x => x))
                Files.Add(new ModFileItem(Path.GetFileName(f), false, new FileInfo(f).Length));
        }
        catch (Exception ex)
        {
            _logService.LogError("Failed to list mod files", ex);
            SetStatusMessage?.Invoke($"ERROR: {ex.Message}");
        }
    }
}
