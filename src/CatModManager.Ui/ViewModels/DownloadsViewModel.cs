using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>The downloads of the open game.</summary>
public sealed partial class DownloadsViewModel : ObservableObject
{
    private readonly IModManagerState _state;
    private readonly IDownloads _downloads;
    private readonly IPluginLogger _log;
    private readonly Dictionary<long, DownloadRow> _rows = new();
    private Dictionary<long, DownloadState> _states = new();
    private IReadOnlyList<object>? _statusViews;
    private long? _gameId;

    public DownloadsViewModel(IModManagerState state, IDownloads downloads, IPluginLogger log)
    {
        _state = state;
        _downloads = downloads;
        _log = log;

        _state.SessionChanged    += OnSessionChanged;
        _downloads.Changed       += OnChanged;
        _downloads.StateChanged  += Refresh;
        Refresh();
    }

    public ObservableCollection<DownloadRow> Rows { get; } = new();

    /// <summary>What each source shows about its account.</summary>
    public IReadOnlyList<object> StatusViews => _statusViews ??= CreateStatusViews();

    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private bool _runsElsewhere;
    [ObservableProperty] private bool _showBatch;
    [ObservableProperty] private string _batchText = "";
    [ObservableProperty] private string _pauseText = "";

    [RelayCommand]
    private void Cancel(DownloadRow row) => _downloads.Cancel(row.Id);

    /// <summary>Tries an ended download again, or opens the page of a waiting one.</summary>
    [RelayCommand]
    private void Retry(DownloadRow row) => _downloads.Retry(row.Id);

    [RelayCommand]
    private void Remove(DownloadRow row) => _downloads.Remove(row.Id);

    [RelayCommand]
    private Task Install(DownloadRow row) => _downloads.Install(row.Id);

    /// <summary>Asks for a file, under a title. Wired by the view.</summary>
    public Func<string, Task<string?>>? AskFile { get; set; }

    [RelayCommand]
    private async Task ChooseFile(DownloadRow row)
    {
        if (AskFile == null || await AskFile($"File of {row.Name}") is not { } file) return;

        try { await _downloads.SupplyAsync(row.Id, file); }
        catch (Exception ex) { _log.LogError($"Could not take '{file}'", ex); }
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (_downloads.IsPaused) _downloads.Resume();
        else _downloads.Pause();
    }

    [RelayCommand]
    private void CancelBatch() => _downloads.CancelBatch();

    private List<object> CreateStatusViews()
    {
        var views = new List<object>();
        foreach (var source in _downloads.Sources)
        {
            try
            {
                if (source.CreateStatusView() is { } view) views.Add(view);
            }
            catch (Exception ex) { _log.LogError($"{source.Id} could not show its status", ex); }
        }

        return views;
    }

    private void OnSessionChanged()
    {
        if (OpenGameId() != _gameId) Refresh();
    }

    private long? OpenGameId() => _state.Games.FirstOrDefault(g => g.IsOpen)?.Id;

    /// <summary>Progress touches its row alone. Anything else may move rows or change the batch.</summary>
    private void OnChanged(DownloadItem item)
    {
        if (!_states.TryGetValue(item.Id, out var state) || state != item.State)
            Refresh();
        else if (_rows.TryGetValue(item.Id, out var row))
            Update(row, item);
    }

    private void Update(DownloadRow row, DownloadItem item) => row.Update(
        item,
        _downloads.Sources.FirstOrDefault(s => s.Id == item.Source)?.DisplayName ?? item.Source,
        !RunsElsewhere);

    private void Refresh()
    {
        var all = _downloads.Items;
        _states = all.ToDictionary(i => i.Id, i => i.State);
        _gameId = OpenGameId();
        RunsElsewhere = _downloads.RunsElsewhere;

        var mine = all.Where(i => i.GameId == _gameId).ToList();
        Show(mine.Where(IsLive)
            .Concat(mine.Where(i => !IsLive(i)).OrderByDescending(i => i.AddedAt).ThenByDescending(i => i.Id))
            .ToList());

        IsEmpty = Rows.Count == 0;
        EmptyText = _gameId == null
            ? "Open a game to see its downloads."
            : "Nothing downloaded for this game yet. On a mod's page, use the download button meant for mod managers.";

        var waiting = all.Where(i => i.State is DownloadState.Queued or DownloadState.WaitingForUser).ToList();
        var elsewhere = waiting.Count(i => i.GameId != _gameId);
        BatchText = $"{waiting.Count} waiting" +
                    (elsewhere > 0 ? $", {elsewhere} of them in other games" : "") +
                    (_downloads.IsPaused ? ". Paused." : "");
        PauseText = _downloads.IsPaused ? "Resume" : "Pause";
        ShowBatch = !RunsElsewhere && (waiting.Count > 0 || _downloads.IsPaused);
    }

    private static bool IsLive(DownloadItem item) =>
        item.State is DownloadState.Running or DownloadState.WaitingForUser or DownloadState.Queued;

    private void Show(IReadOnlyList<DownloadItem> items)
    {
        var kept = items.Select(i => i.Id).ToHashSet();
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (!kept.Contains(Rows[i].Id))
            {
                _rows.Remove(Rows[i].Id);
                Rows.RemoveAt(i);
            }

        for (int i = 0; i < items.Count; i++)
        {
            var isNew = !_rows.TryGetValue(items[i].Id, out var row);
            row ??= _rows[items[i].Id] = new DownloadRow(items[i].Id);
            Update(row, items[i]);

            if (isNew) Rows.Insert(i, row);
            else if (Rows[i] != row) Rows.Move(Rows.IndexOf(row), i);
        }
    }
}
