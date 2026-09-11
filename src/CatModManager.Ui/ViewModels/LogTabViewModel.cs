using System.Collections.ObjectModel;
using CatModManager.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// The buffer behind the LOG tab, and the level the tab is showing.
///
/// <see cref="Entries"/> holds everything the session logged whatever is on screen, so raising
/// <see cref="MinimumLevel"/> also hides what already went by, and lowering it brings it back. A
/// filter that only applied to the next line would make reproducing the problem the price of
/// looking at it.
/// </summary>
public partial class LogTabViewModel : ObservableObject
{
    /// <summary>How many lines the tab keeps. A single mount logs one line per mod.</summary>
    private const int BufferLines = 2000;

    /// <summary>Everything logged this session, oldest first.</summary>
    public ObservableCollection<LogEntry> Entries { get; } = new();

    /// <summary>The part of <see cref="Entries"/> at or above <see cref="MinimumLevel"/>.</summary>
    public ObservableCollection<LogEntry> Displayed { get; } = new();

    [ObservableProperty] private LogLevel _minimumLevel = LogLevel.Info;

    /// <summary>Bound to the toggle above the list, which is the only level choice the tab offers.</summary>
    public bool ShowOnlyErrors
    {
        get => MinimumLevel == LogLevel.Error;
        set => MinimumLevel = value ? LogLevel.Error : LogLevel.Info;
    }

    public void Add(LogEntry entry)
    {
        Entries.Add(entry);
        if (Entries.Count > BufferLines)
        {
            var dropped = Entries[0];
            Entries.RemoveAt(0);
            if (Passes(dropped)) Displayed.RemoveAt(0);
        }

        if (Passes(entry)) Displayed.Add(entry);
    }

    public void Clear()
    {
        Entries.Clear();
        Displayed.Clear();
    }

    partial void OnMinimumLevelChanged(LogLevel value)
    {
        Displayed.Clear();
        foreach (var entry in Entries)
            if (Passes(entry)) Displayed.Add(entry);

        OnPropertyChanged(nameof(ShowOnlyErrors));
    }

    private bool Passes(LogEntry entry) => entry.Level >= MinimumLevel;
}
