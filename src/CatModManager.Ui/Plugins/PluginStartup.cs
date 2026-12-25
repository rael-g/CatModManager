using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;
using CatModManager.Core.Services;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Plugins;

/// <summary>What is looked at once the main window is up: nothing is installed without a click.</summary>
public sealed class PluginStartup(PluginSession session, PluginStore store, PluginCatalog catalog, ILogService log)
{
    /// <param name="alone">No other instance is running.</param>
    /// <param name="noPlugins">CMM was opened without any.</param>
    public bool OwesFirstRun(bool alone, bool noPlugins) =>
        alone && !noPlugins && session.Development.Count == 0 && store.OwesFirstRun;

    /// <summary>
    /// What the change of the SDK left behind and was not reported yet. Nothing to report settles it.
    /// </summary>
    public IReadOnlyList<LeftBehindPlugin> LeftBehind()
    {
        if (!store.SdkChanged) return [];

        var names = session.List().ToDictionary(p => p.Id, p => p.Name, StringComparer.OrdinalIgnoreCase);
        var left = session.Skipped
            .Where(s => s.Why == PluginSkip.Incompatible && !s.Development)
            .Select(s => new LeftBehindPlugin(s.Id, names.GetValueOrDefault(s.Id, s.Id), s.Reason))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (left.Count == 0) store.SdkReported();
        return left;
    }

    /// <returns>How many installed plugins have an update, sending nuget.org their ids only.</returns>
    public async Task<int> CountUpdatesAsync(CancellationToken cancellation)
    {
        var inDevelopment = session.Development.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var records = store.All()
            .Where(r => r.Owners != null && r.Removal == PluginRemoval.None && !inDevelopment.Contains(r.Id)).ToList();
        if (records.Count == 0) return 0;

        try
        {
            var found = await Task.WhenAll(records.Select(async record =>
            {
                var published = await catalog.LookUpAsync(record.Id, record.Version, cancellation);
                var incompatible = session.Skipped.Any(s => s.Why == PluginSkip.Incompatible
                                                               && s.Id.Equals(record.Id, StringComparison.OrdinalIgnoreCase));
                var update = PluginCatalog.UpdateOf(record, published, incompatible);
                return update != null && update.Version != record.FailedVersion;
            }));
            var count = found.Count(has => has);
            log.Log($"[Plugins] Checked for updates: {count} found.");
            return count;
        }
        catch (PluginFeedException ex)
        {
            log.Log($"[Plugins] Could not check for updates: {ex.Message}");
            return 0;
        }
    }
}
