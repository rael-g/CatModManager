using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>The FILES tab: what is in the inspected mod's folder, and who else claims it.</summary>
public partial class FilesTabViewModel : ObservableObject
{
    private readonly IModManagerState _state;
    private readonly Func<Task>       _manageDecisions;
    private readonly IPluginLogger    _log;

    private IModInfo? _mod;

    /// <summary>
    /// Whether the mod shown is one CMM captures into. The tab shows what it kept; what was ignored
    /// left no file to show, so the rules behind both live one click away.
    /// </summary>
    [ObservableProperty] private bool _isCapture;

    public FilesTabViewModel(IModManagerState state, Func<Task> manageDecisions, IPluginLogger log)
    {
        _state           = state;
        _manageDecisions = manageDecisions;
        _log             = log;

        state.InspectedModChanged += Show;
        Show();
    }

    /// <summary>
    /// The mod's folder as a tree, held in a collection because that is what a TreeView binds to.
    /// Empty until a mod is on screen.
    /// </summary>
    public ObservableCollection<ModFileNode> Files { get; } = new();

    [RelayCommand]
    private Task ManageDecisions() => _manageDecisions();

    [RelayCommand]
    private async Task PromoteToMod(ModFileNode node)
    {
        if (CanActOn(node) && await _state.PromoteCaptureAsync(_mod!, node.ModPath)) Reload();
    }

    [RelayCommand]
    private async Task SendBackToGameFolder(ModFileNode node)
    {
        if (CanActOn(node) && await _state.ReturnCaptureAsync(_mod!, node.ModPath)) Reload();
    }

    /// <summary>The root is the mod folder itself, and moving it out of itself means nothing.</summary>
    private bool CanActOn(ModFileNode node) => _mod != null && node.ModPath.Length > 0;

    private void Show()
    {
        _mod      = _state.InspectedMod;
        IsCapture = _mod?.IsOverwrite ?? false;
        Reload();
    }

    private void Reload()
    {
        Files.Clear();
        if (_mod is not { } mod) return;

        try
        {
            var root = ModFileNode.Of(mod);
            Files.Add(root);
            _ = MarkConflictsAsync(mod, root);
        }
        catch (Exception ex)
        {
            _log.LogError("Failed to list mod files", ex);
            _state.ShowStatus($"ERROR: {ex.Message}");
        }
    }

    /// <summary>
    /// The files arrive before the overrides do, because listing one folder is cheap and comparing
    /// every mod against every other one is not.
    /// </summary>
    private async Task MarkConflictsAsync(IModInfo mod, ModFileNode root)
    {
        try { root.Mark(await _state.GetConflictsAsync(mod)); }
        catch (Exception ex) { _log.LogError("Failed to read the conflict report", ex); }
    }
}
