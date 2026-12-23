using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>The TOOLS tab: the tools, the one being edited, and what the last launch had to say.</summary>
public partial class ToolsTabViewModel : ObservableObject
{
    private readonly IModManagerState _state;

    [ObservableProperty] private IExternalTool? _selectedTool;

    public ToolsTabViewModel(IModManagerState state)
    {
        _state = state;

        state.ToolsChanged += () =>
        {
            Sync();
            OnPropertyChanged(nameof(Status));
        };
        Sync();
    }

    public ObservableCollection<IExternalTool> Tools { get; } = new();

    public string Status => _state.ToolStatus;

    [RelayCommand]
    private Task LaunchTool(IExternalTool tool) => _state.LaunchToolAsync(tool);

    [RelayCommand]
    private void RemoveTool(IExternalTool? tool)
    {
        if (tool == null) return;
        _state.RemoveTool(tool);
        if (SelectedTool == tool) SelectedTool = null;
        Sync();
    }

    /// <summary>Adds an empty tool and selects it for editing.</summary>
    [RelayCommand]
    public void AddTool()
    {
        var tool = _state.AddTool();
        Sync();
        SelectedTool = tool;
    }

    /// <summary>Fills the command of the selected tool, naming it if it has no name yet.</summary>
    public void SetExecutable(string exePath)
    {
        if (SelectedTool == null || string.IsNullOrEmpty(exePath)) return;

        SelectedTool.ExecutablePath = exePath;
        if (string.IsNullOrWhiteSpace(SelectedTool.Name) || SelectedTool.Name == "New tool")
            SelectedTool.Name = Path.GetFileNameWithoutExtension(exePath);

        Save();
    }

    /// <summary>Saves what the editor changed.</summary>
    public void Save() => _state.SaveTools();

    private void Sync()
    {
        var now = _state.Tools;
        if (Tools.SequenceEqual(now)) return;

        var selected = SelectedTool;

        for (int i = Tools.Count - 1; i >= 0; i--)
            if (!now.Contains(Tools[i])) Tools.RemoveAt(i);

        for (int i = 0; i < now.Count; i++)
        {
            int at = Tools.IndexOf(now[i]);
            if (at < 0) Tools.Insert(i, now[i]);
            else if (at != i) Tools.Move(at, i);
        }

        SelectedTool = selected != null && Tools.Contains(selected) ? selected : null;
    }
}
