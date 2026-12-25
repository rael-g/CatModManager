using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;
using CatModManager.Core.Services;
using CatModManager.Ui.Plugins;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>What the window of plugins asks of the person in front of it.</summary>
public interface IPluginDialogs
{
    Task<bool> ConfirmInstallAsync(PluginQuestion question);
    Task<(bool Confirmed, bool DeleteData)> ConfirmUninstallAsync(string name);
    Task<string?> PickPackageAsync();
}

/// <summary>The installed plugins and the search of nuget.org.</summary>
public sealed partial class PluginsViewModel(
    PluginSession session, PluginStore store, PluginCatalog catalog, PluginInstalls installs, ILogService log,
    UiExtensionHost? host = null) : ObservableObject, IDisposable
{
    public const int InstalledTab = 0;
    public const int SearchTab = 1;
    public const string TakesEffect = "Takes effect when CMM next opens.";

    private const int PageSize = 20;

    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<string, PublishedPlugin> _published = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _search;
    private string _query = "";
    private int _found;

    public IPluginDialogs? Dialogs { get; set; }

    public ObservableCollection<InstalledPluginRow> Installed { get; } = new();
    public ObservableCollection<FoundPluginRow> Found { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Footer))]
    private int _tab;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Footer))]
    private string _searchMessage = "";
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty] private bool _nothingInstalled;

    /// <summary>What is being done, or what went wrong.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Footer))]
    private string _status = "";

    /// <summary>The status, unless the search on screen already says the same.</summary>
    public string Footer => Tab == SearchTab && Status == SearchMessage ? "" : Status;

    /// <summary>Set once anything was changed.</summary>
    [ObservableProperty] private bool _changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    /// <summary>Shows what is installed, then asks nuget.org about it and searches.</summary>
    public async Task OpenAsync()
    {
        Refresh();
        var search = _search == null ? SearchAsync() : Task.CompletedTask;
        await LookUpInstalledAsync();
        await search;
    }

    /// <summary>Opens on the search for the plugin with exactly this id.</summary>
    public Task FindAsync(string id)
    {
        Tab = SearchTab;
        SearchText = id;
        return SearchAsync(exactly: id);
    }

    [RelayCommand]
    private Task Search() => SearchAsync();

    [RelayCommand]
    private Task LoadMore() => SearchAsync(more: true);

    private async Task SearchAsync(bool more = false, string? exactly = null)
    {
        _search?.Cancel();
        var search = _search = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);

        if (!more)
        {
            _query = exactly != null ? "packageid:" + exactly : SearchText.Trim();
            _found = 0;
            Found.Clear();
        }
        HasMore = false;
        IsSearching = true;
        SearchMessage = "Searching nuget.org…";

        try
        {
            var page = await catalog.Feed.SearchAsync(_query, _found, PageSize, search.Token);
            _found += page.Plugins.Count;

            var rows = page.Plugins
                .Where(p => exactly == null || p.Id.Equals(exactly, StringComparison.OrdinalIgnoreCase))
                .Select(p => new FoundPluginRow(p)).ToList();
            foreach (var row in rows) Found.Add(row);

            HasMore = page.Plugins.Count > 0 && _found < page.Total;
            SearchMessage = Found.Count > 0 ? ""
                : exactly != null ? $"nuget.org has no plugin with the id {exactly}."
                : "No plugins found.";
            IsSearching = false;

            await Task.WhenAll(rows.Select(row => DescribeAsync(row, search.Token)));
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested) { }
        catch (PluginFeedException ex)
        {
            log.Log($"[Plugins] The search failed: {ex.Message}");
            SearchMessage = ex.Message;
            IsSearching = false;
        }
    }

    private async Task DescribeAsync(FoundPluginRow row, CancellationToken cancellation)
    {
        var record = Recorded(row.Id);
        try
        {
            var published = await catalog.LookUpAsync(row.Id, record?.Version, cancellation);
            Describe(row, record, published);
        }
        catch (PluginFeedException ex)
        {
            row.Fit = ex.Message;
            row.Unfit = true;
        }
    }

    private void Describe(FoundPluginRow row, PluginRecord? record, PublishedPlugin published)
    {
        var (best, newer, why) = published.Choice;
        row.Warning = PluginWarnings.Of(best);
        row.Version = best?.Version ?? row.Plugin.Version;
        row.Unfit = best == null;
        row.IsUpdate = false;
        row.ReplacesAFile = false;
        row.Offered = null;

        if (record is { Removal: PluginRemoval.None, Owners: null })
        {
            row.IsUpdate = true;
            row.ReplacesAFile = best != null;
            row.Offered = best;
            row.Fit = $"Version {record.Version} is installed from a file."
                      + (best == null ? "" : $" {best.Version} of nuget.org can take its place.");
            return;
        }

        if (record != null && record.Removal == PluginRemoval.None)
        {
            row.IsUpdate = true;
            row.Offered = PluginCatalog.UpdateOf(record, published, IsIncompatible(record.Id));
            row.Fit = row.Offered != null ? $"Version {record.Version} is installed. {row.Offered.Version} works here."
                : best == null ? $"Version {record.Version} is installed."
                : $"Version {record.Version} is installed. There is no newer one for this CMM.";
            return;
        }

        row.Offered = best;
        row.Fit = best == null ? why!
            : newer == null ? "Works with this CMM."
            : $"{best.Version} works with this CMM. {newer} is newer and does not.";
    }

    private PluginRecord? Recorded(string id) =>
        store.All().FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private bool IsIncompatible(string id) =>
        session.Skipped.Any(s => s.Why == PluginSkip.Incompatible && s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the list again, keeping what nuget.org already said.</summary>
    public void Refresh()
    {
        var records = store.All().ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        Installed.Clear();
        foreach (var plugin in session.List())
        {
            var record = plugin.State == PluginState.Development ? null : records.GetValueOrDefault(plugin.Id);
            var row = new InstalledPluginRow(plugin, record, host?.DescribeContributions(plugin.Id) ?? "");
            Annotate(row);
            Installed.Add(row);
        }
        NothingInstalled = Installed.Count == 0;
    }

    private async Task LookUpInstalledAsync()
    {
        var unknown = Installed.Where(r => r.Record?.Owners != null && !_published.ContainsKey(r.Id)).ToList();
        try
        {
            await Task.WhenAll(unknown.Select(async row =>
                _published[row.Id] = await catalog.LookUpAsync(row.Id, row.Record!.Version, _closing.Token)));
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { return; }
        catch (PluginFeedException ex)
        {
            Status = ex.Message;
        }
        foreach (var row in Installed) Annotate(row);
    }

    private void Annotate(InstalledPluginRow row)
    {
        if (row.Record is not { Owners: not null } record || !_published.TryGetValue(row.Id, out var published)) return;

        row.Update = PluginCatalog.UpdateOf(record, published, IsIncompatible(row.Id));
        row.Warning = PluginWarnings.Of(published.Installed);
        row.Note =
            published.Gone ? "No longer on nuget.org."
            : published.Choice.Best == null && IsIncompatible(row.Id) ? "No version works with this CMM yet."
            : published.Choice.Newer is { } newer && newer != record.Version
                ? $"Version {newer} is out, and does not work with this CMM."
                : "";
    }

    /// <summary>Runs one change at a time, and says that it takes effect later.</summary>
    private async Task ChangeAsync(Func<Task<bool>> change)
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = "";
        try
        {
            if (!await change()) return;

            Changed = true;
            _published.Clear();
            Refresh();
            foreach (var row in Found.ToList()) await DescribeAsync(row, _closing.Token);
            await LookUpInstalledAsync();
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is PluginFeedException or PluginInstallException)
        {
            Status = ex.Message;
        }
        finally { IsBusy = false; }
    }

    private async Task<bool> FetchAsync(WantedPlugin plugin, bool update)
    {
        var result = await installs.PublishedAsync(
            [plugin], update, Dialogs!.ConfirmInstallAsync, text => Status = text, _closing.Token);
        if (result == null) return false;

        Status = result.Errors.Count > 0 ? string.Join('\n', result.Errors) : "";
        return result.Installed > 0;
    }

    [RelayCommand]
    private Task InstallFound(FoundPluginRow row) => ChangeAsync(async () =>
        row.Offered is { } version
        && await FetchAsync(new WantedPlugin(row.Name, version, row.Plugin.Owners), row.IsUpdate));

    [RelayCommand]
    private Task Update(InstalledPluginRow row) => ChangeAsync(async () =>
        row.Update is { } version
        && await FetchAsync(
            new WantedPlugin(row.Name, version, await catalog.OwnersAsync(row.Id, _closing.Token)), update: true));

    [RelayCommand]
    private Task InstallFile() => ChangeAsync(async () =>
    {
        if (await Dialogs!.PickPackageAsync() is not { } package) return false;

        Status = "Checking the package…";
        var (plugin, sha512) = await Task.Run(() => store.Inspect(package));
        Status = "";
        if (!await Dialogs.ConfirmInstallAsync(PluginQuestion.Local(plugin, $"the file {package}"))) return false;

        await Task.Run(() => store.Install(package, sha512));
        return true;
    });

    [RelayCommand]
    private Task InstallFolder(InstalledPluginRow row) => ChangeAsync(async () =>
    {
        var plugin = store.InspectFolder(row.Id);
        if (!await Dialogs!.ConfirmInstallAsync(PluginQuestion.Local(plugin, $"the folder {row.Id}"))) return false;

        await Task.Run(() => store.InstallFolder(row.Id));
        return true;
    });

    [RelayCommand]
    private Task Uninstall(InstalledPluginRow row) => ChangeAsync(async () =>
    {
        var (confirmed, deleteData) = await Dialogs!.ConfirmUninstallAsync(row.Name);
        if (confirmed) store.Uninstall(row.Id, deleteData);
        return confirmed;
    });

    [RelayCommand]
    private Task TurnOff(InstalledPluginRow row) => ChangeAsync(() =>
    {
        store.TurnOff(row.Id);
        return Task.FromResult(true);
    });

    [RelayCommand]
    private Task TurnOn(InstalledPluginRow row) => ChangeAsync(() =>
    {
        store.TurnOn(row.Id);
        return Task.FromResult(true);
    });

    [RelayCommand]
    private Task TryAgain(InstalledPluginRow row) => ChangeAsync(() =>
    {
        store.TryAgain(row.Id);
        return Task.FromResult(true);
    });

    /// <summary>Stops what is still being asked or fetched.</summary>
    public void Dispose() => _closing.Cancel();
}
