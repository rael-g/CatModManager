using System.Linq;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CatModManager.Ui.ViewModels;

/// <summary>One download as the screen shows it, kept while the item changes.</summary>
public sealed partial class DownloadRow : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private string _stateText = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string? _failure;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isWaiting;
    [ObservableProperty] private bool _canCancel;
    [ObservableProperty] private bool _canOpenPage;
    [ObservableProperty] private bool _canInstall;
    [ObservableProperty] private bool _canRetry;
    [ObservableProperty] private bool _canRemove;

    public DownloadRow(long id) => Id = id;

    public long Id { get; }

    /// <param name="actionable">False when this CMM only lists the downloads.</param>
    public void Update(DownloadItem item, string source, bool actionable)
    {
        var state = item.State;

        Name = item.Name;
        Details = string.Join("  ·  ", new[] { source, item.FileName, item.Version }
            .Where(part => !string.IsNullOrEmpty(part)));
        Progress = item.Progress;
        StateText = state switch
        {
            DownloadState.Queued         => "Queued",
            DownloadState.Running        => item.Progress > 0 ? $"Downloading, {(int)item.Progress}%" : "Downloading",
            DownloadState.WaitingForUser => "Waiting for your click",
            DownloadState.Completed      => "Downloaded",
            DownloadState.Failed         => "Failed",
            DownloadState.Cancelled      => "Cancelled",
            DownloadState.Interrupted    => "Interrupted",
            _                            => "",
        };
        Failure = state == DownloadState.Failed ? item.Message : null;
        IsRunning = state == DownloadState.Running;
        IsWaiting = state == DownloadState.WaitingForUser;

        var ended = state is DownloadState.Failed or DownloadState.Cancelled or DownloadState.Interrupted;
        CanCancel = actionable && state is DownloadState.Queued or DownloadState.Running or DownloadState.WaitingForUser;
        CanOpenPage = actionable && IsWaiting;
        CanInstall = actionable && state == DownloadState.Completed;
        CanRetry = actionable && ended;
        CanRemove = actionable && (ended || state == DownloadState.Completed);
    }
}
