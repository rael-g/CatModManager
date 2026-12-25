using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.Ui.Models;
using CatModManager.Ui.Services;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.Ui.Plugins;

namespace CatModManager.Ui.ViewModels;

public partial class PluginBrowserViewModel : ObservableObject
{
    private readonly NuGetPluginService _nuget;
    private readonly ILogService        _log;
    private readonly PluginStore        _store;
    private readonly PluginSession      _session;
    private readonly UiExtensionHost?   _uiExtensionHost;

    private int _currentSkip;
    private int _totalHits;
    private CancellationTokenSource? _searchCts;

    [ObservableProperty] private string _searchText    = string.Empty;
    [ObservableProperty] private string _selectedSort  = "Relevance";
    [ObservableProperty] private bool   _isLoading;
    [ObservableProperty] private string _statusMessage = "Search for plugins or browse all CMM plugins below.";
    [ObservableProperty] private bool   _hasMore;

    public ObservableCollection<NuGetPackageEntry>   SearchResults   { get; } = new();
    public ObservableCollection<InstalledPluginItem> InstalledPlugins { get; } = new();

    public string[] SortOptions { get; } = ["Relevance", "Most Downloaded", "Newest"];

    partial void OnSearchTextChanged(string value)  => _ = RunSearchAsync(reset: true);
    partial void OnSelectedSortChanged(string value) => _ = RunSearchAsync(reset: true);

    public PluginBrowserViewModel(
        NuGetPluginService nuget, ILogService log, PluginStore store, PluginSession session,
        UiExtensionHost? uiExtensionHost = null)
    {
        _nuget           = nuget;
        _log             = log;
        _store           = store;
        _session         = session;
        _uiExtensionHost = uiExtensionHost;
    }

    public void Initialize()
    {
        _ = RunSearchAsync(reset: true);
        RefreshInstalledPlugins();
    }


    [RelayCommand]
    private Task Search() => RunSearchAsync(reset: true);

    [RelayCommand]
    private Task LoadMore() => RunSearchAsync(reset: false);

    private async Task RunSearchAsync(bool reset)
    {
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        if (reset)
        {
            _currentSkip = 0;
            SearchResults.Clear();
            HasMore = false;
        }

        IsLoading = true;
        StatusMessage = "Searching…";

        try
        {
            string? sortBy = SelectedSort switch
            {
                "Most Downloaded" => "totalDownloads",
                "Newest"          => "lastEdited",
                _                 => null
            };

            var (results, total) = await _nuget.SearchAsync(
                SearchText, sortBy, take: 20, skip: _currentSkip, ct);

            if (ct.IsCancellationRequested) return;

            _totalHits    = total;
            _currentSkip += results.Count;

            foreach (var r in results)
                SearchResults.Add(r);

            HasMore = SearchResults.Count < _totalHits;
            StatusMessage = SearchResults.Count == 0
                ? "No plugins found."
                : $"{_totalHits} plugin{(_totalHits == 1 ? "" : "s")} found — showing {SearchResults.Count}";
        }
        catch (OperationCanceledException) { /* new search started */ }
        catch (Exception ex)
        {
            _log.LogError("[Plugins] Search failed", ex);
            StatusMessage = $"Search failed: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public void RefreshInstalledPlugins()
    {
        InstalledPlugins.Clear();

        foreach (var plugin in _session.List())
        {
            InstalledPlugins.Add(new InstalledPluginItem
            {
                DisplayName   = plugin.Name,
                Version       = plugin.Version,
                Author        = plugin.Author,
                Status        = plugin.Reason is { } reason ? $"{Said(plugin.State)}: {reason}" : Said(plugin.State),
                CanUninstall  = plugin.Operations.HasFlag(PluginOperations.Uninstall),
                PackageId     = plugin.Id,
                Contributions = _uiExtensionHost?.DescribeContributions(plugin.Id) ?? string.Empty
            });
        }
    }

    private static string Said(PluginState state) => state switch
    {
        PluginState.Loaded          => "Loaded",
        PluginState.OnNextStart     => "On the next start",
        PluginState.AfterUnmounting => "After unmounting and restarting",
        PluginState.TurnedOff       => "Turned off",
        PluginState.NotLoaded       => "Not loaded",
        PluginState.Development     => "Development",
        _                           => "Not installed by CMM",
    };

    [RelayCommand]
    private void UninstallInstalled(InstalledPluginItem? item)
    {
        if (item?.PackageId == null) return;
        _store.Uninstall(item.PackageId, deleteData: false);
        RefreshInstalledPlugins();
        StatusMessage = $"{item.DisplayName} goes when CMM next opens. Its data stays.";
    }
}
