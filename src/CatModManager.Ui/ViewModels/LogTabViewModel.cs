using System.Collections.ObjectModel;
using System.IO;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// The buffer behind the LOG tab, and whether it is showing only errors.
///
/// <see cref="Entries"/> holds every line whatever is on screen, so showing only errors also hides
/// what already went by, and turning it off brings it back.
/// </summary>
public partial class LogTabViewModel : ObservableObject
{
    /// <summary>How many lines the tab keeps. A single mount logs one line per mod.</summary>
    private const int BufferLines = 2000;

    private readonly IModManagerState _state;

    [ObservableProperty] private bool _showOnlyErrors;

    public LogTabViewModel(IModManagerState state)
    {
        _state = state;
        state.Logged += Add;
    }

    /// <summary>The lines kept, oldest first.</summary>
    public ObservableCollection<LogLine> Entries { get; } = new();

    /// <summary>The part of <see cref="Entries"/> the filter lets through.</summary>
    public ObservableCollection<LogLine> Displayed { get; } = new();

    public bool HasLogFile => !string.IsNullOrEmpty(_state.LogFilePath);

    public void Add(LogLine line)
    {
        Entries.Add(line);
        if (Entries.Count > BufferLines)
        {
            var dropped = Entries[0];
            Entries.RemoveAt(0);
            if (Passes(dropped)) Displayed.RemoveAt(0);
        }

        if (Passes(line)) Displayed.Add(line);
    }

    [RelayCommand]
    public void Clear()
    {
        Entries.Clear();
        Displayed.Clear();
    }

    [RelayCommand]
    private void OpenLogFolder()
    {
        if (Path.GetDirectoryName(_state.LogFilePath) is not { Length: > 0 } folder) return;

        if (!Directory.Exists(folder)) _state.ShowStatus($"Folder not found: {folder}");
        else if (DesktopOpen.Try(folder) is { } failure) _state.ShowStatus($"Could not open {folder}: {failure}");
    }

    partial void OnShowOnlyErrorsChanged(bool value)
    {
        Displayed.Clear();
        foreach (var line in Entries)
            if (Passes(line)) Displayed.Add(line);
    }

    private bool Passes(LogLine line) => line.IsError || !ShowOnlyErrors;
}
