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
    [ObservableProperty] private string _installText = "Install";
    [ObservableProperty] private bool _canRetry;
    [ObservableProperty] private bool _canRemove;
    [ObservableProperty] private bool _canChooseFile;
    [ObservableProperty] private bool _showsPageHint;
    [ObservableProperty] private string? _note;

    public DownloadRow(long id) => Id = id;

    public long Id { get; }

    /// <param name="actionable">False when this CMM only lists the downloads.</param>
    public void Update(DownloadItem item, string source, bool actionable)
    {
        var state = item.State;
        var unsourced = item.Source.Length == 0;

        Name = item.Name;
        Details = string.Join("  ·  ", new[] { source, item.FileName, item.Version }
            .Where(part => !string.IsNullOrEmpty(part)));
        Progress = item.Progress;
        StateText = state switch
        {
            DownloadState.Queued         => "Queued",
            DownloadState.Running        => item.Progress > 0 ? $"Downloading, {(int)item.Progress}%" : "Downloading",
            DownloadState.WaitingForUser => unsourced ? "Waiting for your file" : "Waiting for your click",
            DownloadState.Completed      => item.ForImport ? "Downloaded for an import" : "Downloaded",
            DownloadState.Failed         => "Failed",
            DownloadState.Cancelled      => "Cancelled",
            DownloadState.Interrupted    => "Interrupted",
            _                            => "",
        };
        Failure = state == DownloadState.Failed ? item.Message : null;
        // The message of a row that waits on its source is the address of the page.
        var awaitsItsSource = state == DownloadState.WaitingForUser && !unsourced;
        Note = (state == DownloadState.Completed || item.ForImport) && state != DownloadState.Failed && !awaitsItsSource
            ? item.Message
            : null;
        IsRunning = state == DownloadState.Running;
        IsWaiting = state == DownloadState.WaitingForUser;

        var ended = state is DownloadState.Failed or DownloadState.Cancelled or DownloadState.Interrupted;
        CanCancel = actionable && !unsourced
                    && state is DownloadState.Queued or DownloadState.Running or DownloadState.WaitingForUser;
        CanOpenPage = actionable && IsWaiting && (!unsourced || item.Page != null);
        ShowsPageHint = IsWaiting && !unsourced;
        CanChooseFile = actionable && item.ForImport && state is not (DownloadState.Completed or DownloadState.Running);
        CanInstall = actionable && state == DownloadState.Completed && item.Hold != ImportHold.OtherPackages;
        InstallText = item.Hold == ImportHold.Answer ? "Answer…" : "Install";
        CanRetry = actionable && ended && !unsourced;
        CanRemove = actionable
                    && (ended || state == DownloadState.Completed || item.ForImport && state != DownloadState.Running);
    }
}
