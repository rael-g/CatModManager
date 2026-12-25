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

public sealed partial class OfferedPluginRow(string id, string name, bool canTick) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string IdBeneath => Name == Id ? "" : Id;
    public bool CanTick { get; } = canTick;

    [ObservableProperty] private bool _ticked;
    [ObservableProperty] private string _detail = "";

    /// <summary>What would be installed, or null.</summary>
    public WantedPlugin? Wanted { get; set; }
}

/// <summary>A window CMM opens on its own, with some plugins and what can be done about them.</summary>
public abstract partial class PluginOfferViewModel(PluginInstalls installs, ILogService log) : ObservableObject, IDisposable
{
    protected CancellationTokenSource Closing { get; } = new();

    public IPluginDialogs? Dialogs { get; set; }

    /// <summary>Raised when there is nothing more for the window to do.</summary>
    public event Action? Done;

    public ObservableCollection<OfferedPluginRow> Rows { get; } = new();

    public abstract string Title { get; }
    public abstract string Intro { get; }
    public abstract string AcceptLabel { get; }
    public virtual string DismissLabel => "Close";
    public virtual bool OffersFile => false;

    [ObservableProperty] private string _message = "";

    /// <summary>Whether what nuget.org was asked did not arrive.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DismissLabel))]
    private bool _canRetry;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand), nameof(InstallFileCommand))]
    private bool _isBusy;

    /// <summary>Whether what the window is about has been shown.</summary>
    protected bool Shown { get; private set; }

    private bool _closed;

    protected abstract Task<IReadOnlyList<OfferedPluginRow>> AskAsync(CancellationToken cancellation);

    protected abstract IReadOnlyList<WantedPlugin> Chosen { get; }

    protected abstract bool Updates { get; }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        CanRetry = false;
        Message = "Asking nuget.org…";
        try
        {
            var rows = await AskAsync(Closing.Token);
            Rows.Clear();
            foreach (var row in rows)
            {
                row.PropertyChanged += (_, _) => AcceptCommand.NotifyCanExecuteChanged();
                Rows.Add(row);
            }
            Shown = true;
            Message = rows.Count == 0 ? "nuget.org has no plugin for this CMM yet." : "";
            Loaded();
            OnPropertyChanged(nameof(DismissLabel));
        }
        catch (OperationCanceledException) when (Closing.IsCancellationRequested) { return; }
        catch (PluginFeedException ex)
        {
            log.Log($"[Plugins] {ex.Message}");
            Message = ex.Message;
            CanRetry = true;
        }
        finally
        {
            IsBusy = false;
            AcceptCommand.NotifyCanExecuteChanged();
        }
    }

    protected virtual void Loaded() { }

    private bool CanAccept() => !IsBusy && Chosen.Count > 0;

    [RelayCommand(CanExecute = nameof(CanAccept))]
    private async Task Accept()
    {
        IsBusy = true;
        try
        {
            var result = await installs.PublishedAsync(
                Chosen, Updates, Dialogs!.ConfirmInstallAsync, text => Message = text, Closing.Token);
            if (result == null) return;

            if (result.Errors.Count == 0) Close();
            else Message = string.Join('\n', result.Errors);
        }
        catch (OperationCanceledException) when (Closing.IsCancellationRequested) { }
        finally { IsBusy = false; }
    }

    private bool IsIdle() => !IsBusy;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task InstallFile()
    {
        IsBusy = true;
        try
        {
            if (await PickAndInstallAsync()) Close();
        }
        catch (PluginInstallException ex)
        {
            Message = ex.Message;
        }
        finally { IsBusy = false; }
    }

    protected virtual Task<bool> PickAndInstallAsync() => Task.FromResult(false);

    [RelayCommand]
    private void Dismiss() => Close();

    /// <summary>Call when the window has closed, however it did.</summary>
    public virtual void WindowClosed() { }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        Done?.Invoke();
    }

    /// <summary>Stops what is still being asked or fetched.</summary>
    public void Dispose() => Closing.Cancel();
}

/// <summary>Ours, offered when no plugin was ever installed.</summary>
public sealed class FirstRunViewModel(PluginStore store, PluginCatalog catalog, PluginInstalls installs, ILogService log)
    : PluginOfferViewModel(installs, log)
{
    private const string NeverOffered = "CmmPlugin.SaveManager";

    public override string Title => "Add plugins";
    public override string Intro =>
        "CatModManager comes without plugins. These are ours, and you can add or remove any of them later.";
    public override string AcceptLabel => "Install";
    public override string DismissLabel => CanRetry || Shown && Rows.Count == 0 ? "Close" : "Not now";
    public override bool OffersFile => true;

    protected override bool Updates => false;

    protected override IReadOnlyList<WantedPlugin> Chosen =>
        Rows.Where(r => r.Ticked).Select(r => r.Wanted!).ToList();

    protected override async Task<IReadOnlyList<OfferedPluginRow>> AskAsync(CancellationToken cancellation)
    {
        var page = await catalog.Feed.SearchAsync("owner:" + CmmPublisher.Owner, 0, 100, cancellation);
        var ours = page.Plugins
            .Where(p => CmmPublisher.Owns(p.Owners) && !p.Id.Equals(NeverOffered, StringComparison.OrdinalIgnoreCase));

        var rows = await Task.WhenAll(ours.Select(async plugin =>
        {
            var published = await catalog.LookUpAsync(plugin.Id, null, cancellation);
            return published.Choice.Best is not { } version
                ? null
                : new OfferedPluginRow(plugin.Id, plugin.Name, canTick: true)
                {
                    Detail = plugin.Description,
                    Wanted = new WantedPlugin(plugin.Name, version, plugin.Owners),
                };
        }));

        return rows.OfType<OfferedPluginRow>()
            .OrderByDescending(r => store.HasSettings(r.Id))
            .ThenBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    protected override async Task<bool> PickAndInstallAsync()
    {
        if (await Dialogs!.PickPackageAsync() is not { } package) return false;

        var (plugin, sha512) = await Task.Run(() => store.Inspect(package));
        if (!await Dialogs.ConfirmInstallAsync(PluginQuestion.Local(plugin, $"the file {package}"))) return false;

        await Task.Run(() => store.Install(package, sha512));
        return true;
    }

    /// <summary>
    /// Closing the window once ours were shown is "Not now", however it was closed. With nothing to
    /// offer there was nothing to say no to.
    /// </summary>
    public override void WindowClosed()
    {
        if (Shown && Rows.Count > 0) store.CloseFirstRun();
    }
}

/// <summary>A plugin that no longer loads because the SDK changed.</summary>
public sealed record LeftBehindPlugin(string Id, string Name, string Reason);

/// <summary>What a new version of CMM left behind.</summary>
public sealed class LeftBehindViewModel(
    IReadOnlyList<LeftBehindPlugin> left, PluginStore store, PluginCatalog catalog, PluginInstalls installs,
    ILogService log) : PluginOfferViewModel(installs, log)
{
    public override string Title => "Plugins to update";
    public override string Intro => "This version of CatModManager does not load these plugins.";
    public override string AcceptLabel => "Update all";

    protected override bool Updates => true;

    protected override IReadOnlyList<WantedPlugin> Chosen => Rows.Select(r => r.Wanted).OfType<WantedPlugin>().ToList();

    protected override async Task<IReadOnlyList<OfferedPluginRow>> AskAsync(CancellationToken cancellation)
    {
        var records = store.All().ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        return await Task.WhenAll(left.Select(async plugin =>
        {
            var record = records[plugin.Id];
            var row = new OfferedPluginRow(plugin.Id, plugin.Name, canTick: false);
            if (record.Owners == null)
            {
                row.Detail = $"{plugin.Reason}. A version for this CMM has to come from where it was obtained.";
                return row;
            }

            var published = await catalog.LookUpAsync(plugin.Id, record.Version, cancellation);

            if (PluginCatalog.UpdateOf(record, published, incompatible: true) is { } version)
            {
                var owners = await catalog.OwnersAsync(plugin.Id, cancellation);
                row.Wanted = new WantedPlugin(plugin.Name, version, owners);
                row.Detail = $"{plugin.Reason}. Version {version.Version} works.";
            }
            else row.Detail = $"{plugin.Reason}. No version on nuget.org works with this CMM yet.";
            return row;
        }));
    }

    protected override void Loaded() => store.SdkReported();
}
