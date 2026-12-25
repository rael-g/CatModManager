using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Services;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Plugins;

/// <param name="NoPlugins">Opens without any.</param>
/// <param name="MayChange">
/// False when another instance is running, which may be using the files: nothing is changed then.
/// </param>
public sealed record PluginStartOptions(
    IReadOnlyList<DevelopmentPlugin> Development, bool NoPlugins = false, bool MayChange = true);

/// <summary>A plugin to load now.</summary>
public sealed record PluginCandidate(string Id, string Version, string Dll, bool Development);

public sealed record SessionPlugin(string Id, string Version, bool Development);

/// <param name="Reason">What the list says of it.</param>
public sealed record SkippedPlugin(string Id, string Version, PluginSkip Why, string Reason, bool Development);

/// <summary>The plugins of this run of CMM.</summary>
public sealed class PluginSession(PluginStore store, ILogService log)
{
    private readonly Dictionary<string, SessionPlugin> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SkippedPlugin> _skipped = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _missingFromMount = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<DevelopmentPlugin> _development = [];
    private bool _mountedUnrecorded;

    public IReadOnlyCollection<SessionPlugin> Loaded => _loaded.Values;

    public IReadOnlyCollection<SkippedPlugin> Skipped => _skipped.Values;

    public IReadOnlyList<DevelopmentPlugin> Development => _development;

    /// <summary>Brings the disk up to date and loads what is to load.</summary>
    /// <param name="load">Loads one plugin, and throws when it does not start.</param>
    public void Start(PluginStartOptions options, Action<PluginCandidate> load)
    {
        _development = options.Development.DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase).ToList();
        if (options.MayChange) Attempt("clean up", store.Sweep);

        var records = store.All();
        var mounted = store.Records.SomethingMounted();
        var plan = PluginStartPlan.Of(new StartFacts(
            records,
            mounted || !options.MayChange,
            options.MayChange && mounted ? store.Records.MountedPlugins() : null,
            options.MayChange ? store.Records.Loading() : new Dictionary<string, string>(),
            _development,
            (id, version) => PluginFolder.MainAssembly(store.FolderOf(id, version), id) != null,
            options.NoPlugins,
            options.MayChange ? store.Copies() : []));

        var unprepared = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (options.MayChange)
        {
            foreach (var change in plan.Changes)
            {
                if (unprepared.ContainsKey(change.Id)) continue;
                if (Attempt($"prepare {change.Id}", () => Apply(change)) is { } failure && change is not DropPluginCopy)
                    unprepared[change.Id] = failure;
            }
        }

        foreach (var plugin in plan.Plugins)
        {
            if (plugin.Skip is { } why) Skip(plugin, why);
            else if (unprepared.TryGetValue(plugin.Id, out var failure) && plugin.Development == null)
                Skip(plugin, PluginSkip.Failed, failure);
            else Load(plugin, options.MayChange, load);
        }

        if (mounted) NoteWhatUnmountingGoesWithout();
    }

    private void NoteWhatUnmountingGoesWithout()
    {
        if (store.Records.MountedPlugins() is not { } then)
        {
            _mountedUnrecorded = _loaded.Count == 0;
            return;
        }

        foreach (var (id, version) in then)
            if (!_loaded.ContainsKey(id))
                _missingFromMount[id] = _skipped.TryGetValue(id, out var skipped) ? skipped.Reason : "Not loaded";
    }

    private void Apply(PluginChange change)
    {
        switch (change)
        {
            case ForgetLoading f: store.Records.SaveLoaded(f.Id, f.Record); break;
            case PutDataBack p: store.PutBack(p.Record); break;
            case RemovePlugin r: store.Remove(r.Record); break;
            case PruneVersions p: store.Prune(p.Id, p.Keep); break;
            case CopyPluginData c: store.CopyData(c.Id); break;
            case DropPluginCopy d: store.DropCopy(d.Id); break;
        }
    }

    private string? Attempt(string what, Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            log.LogError($"[Plugins] Could not {what}", ex);
            return ex.Message;
        }
    }

    private void Skip(PluginDecision plugin, PluginSkip why, string? detail = null)
    {
        var reason = why switch
        {
            PluginSkip.TurnedOff => "Turned off",
            PluginSkip.Died => PluginStartPlan.DiedReason,
            PluginSkip.FilesMissing => "Its files are missing",
            PluginSkip.NoPlugins => "CMM was opened with --no-plugins",
            PluginSkip.ReplacedByDevelopment => "The one in development with this id is loaded",
            PluginSkip.WaitsForUnmount => "Waits for what is mounted to be unmounted",
            _ => detail ?? "It did not start",
        };
        if (why == PluginSkip.ReplacedByDevelopment)
            log.Log($"[Plugins] {plugin.Id}: the one in development is loaded in place of the installed one.");
        else
        {
            _skipped[plugin.Id] = new SkippedPlugin(plugin.Id, plugin.Version, why, reason, plugin.Development != null);
            if (why is PluginSkip.Failed or PluginSkip.Incompatible or PluginSkip.Died or PluginSkip.FilesMissing)
                log.Log($"[Plugins] {plugin.Id} is not loaded: {reason}");
        }
    }

    private void Load(PluginDecision plugin, bool mayChange, Action<PluginCandidate> load)
    {
        var dev = plugin.Development;
        var dll = dev?.Dll ?? PluginFolder.MainAssembly(store.FolderOf(plugin.Id, plugin.Version), plugin.Id)!;
        var version = plugin.Version;
        string? failure = null;
        var why = PluginSkip.Failed;

        if (mayChange) store.Records.MarkLoading(plugin.Id, dev?.Stamp ?? version);
        store.Step("loading marked");
        try
        {
            if (dev != null) version = PluginAssemblyMetadata.Read(dll).Version;
            if (store.Host.Problem(dll) is { } problem) (why, failure) = (PluginSkip.Incompatible, problem);
            else load(new PluginCandidate(plugin.Id, version, dll, dev != null));
        }
        catch (Exception ex)
        {
            log.LogError($"Failed to load plugin {plugin.Id}", ex);
            failure = ex.Message;
        }
        store.Step("load ran");

        if (failure == null) _loaded[plugin.Id] = new SessionPlugin(plugin.Id, version, dev != null);
        else Skip(plugin with { Version = version }, why, failure);

        if (mayChange) Attempt($"record the loading of {plugin.Id}", () => Record(plugin, failure));
    }

    private void Record(PluginDecision plugin, string? failure)
    {
        var record = plugin.Development == null ? store.Records.Find(plugin.Id) : null;
        if (record == null || plugin.Version != record.Version)
        {
            store.Records.SaveLoaded(plugin.Id, null);
        }
        else if (failure == null)
        {
            var updated = record.IsUpdating;
            store.Records.SaveLoaded(plugin.Id, record with
            {
                Proven = record.Version,
                FailedVersion = updated ? null : record.FailedVersion,
                FailedReason = updated ? null : record.FailedReason,
            });
            store.Step("recorded as loaded");
            if (updated && !store.Records.SomethingMounted())
            {
                store.DropCopy(record.Id);
                store.Step("copy dropped");
                store.Prune(record.Id, [record.Version]);
            }
        }
        else
        {
            store.Records.SaveLoaded(plugin.Id, record.IsUpdating
                ? record with { PutBack = true, FailedVersion = record.Version, FailedReason = failure }
                : null);
        }
    }

    /// <summary>The installed plugins and those in development, with what can be asked of each.</summary>
    public IReadOnlyList<PluginListing> List() => PluginList.Of(new ListFacts(
        store.All(), _loaded.Values, _skipped.Values, _development, store.NotInstalledByCmm(),
        store.Records.SomethingMounted(), Describe));

    private PluginAssemblyMetadata? Describe(string id, string version)
    {
        var dll = version.Length == 0
            ? _development.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase))?.Dll
            : PluginFolder.MainAssembly(store.FolderOf(id, version), id);
        try
        {
            return dll == null ? null : PluginAssemblyMetadata.Read(dll);
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException)
        {
            return null;
        }
    }

    /// <summary>Call before mounting: what is loaded now is what loads while the mount stands.</summary>
    public void RecordMounted()
    {
        _missingFromMount.Clear();
        _mountedUnrecorded = false;
        store.Records.RecordMountedPlugins(
            _loaded.Values.Where(p => !p.Development).ToDictionary(p => p.Id, p => p.Version));
    }

    /// <summary>What to say before unmounting, or null when no plugin of the mount is missing.</summary>
    public string? UnmountingGoesWithout() =>
        _mountedUnrecorded
            ? "Plugins may have been there when it was mounted, and none is loaded. Unmounting goes without them."
            : _missingFromMount.Count == 0
            ? null
            : "Unmounting goes without these plugins, which were there when it was mounted:\n"
              + string.Join('\n', _missingFromMount.OrderBy(p => p.Key).Select(p => $"{p.Key}: {p.Value}"));
}
