using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>A plugin of nuget.org the user chose to install or update.</summary>
public sealed record WantedPlugin(string Name, FeedVersion Version, IReadOnlyList<string> Owners);

/// <param name="Errors">What could not be installed, and why, one line each.</param>
public sealed record PluginInstallResult(int Installed, IReadOnlyList<string> Errors);

/// <summary>Asks, then downloads and installs, the same for every window that offers plugins.</summary>
public sealed class PluginInstalls(PluginCatalog catalog, PluginStore store, ILogService log)
{
    /// <param name="ask">Shows the question and tells whether it was accepted.</param>
    /// <param name="say">Takes what is being done, as it goes.</param>
    /// <returns>Null when the question was declined.</returns>
    public async Task<PluginInstallResult?> PublishedAsync(
        IReadOnlyList<WantedPlugin> wanted, bool update, Func<PluginQuestion, Task<bool>> ask, Action<string> say,
        CancellationToken cancellation)
    {
        var records = store.All().ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        var question = PluginQuestion.Published(wanted.Select(w => new PluginQuestion.FromNuGet(
            w.Version.Id, w.Name, w.Version.Version, w.Owners,
            update && store.DataTooLargeToCopy(w.Version.Id), records.GetValueOrDefault(w.Version.Id))).ToList(), update);
        if (!await ask(question)) return null;

        var installed = 0;
        var errors = new List<string>();
        foreach (var plugin in wanted)
        {
            say($"Downloading {plugin.Name}…");
            var progress = new Immediate<FeedProgress>(p => say(p.Total is > 0 and var total
                ? $"Downloading {plugin.Name}… {p.Received * 100 / total}%"
                : $"Downloading {plugin.Name}… {FileSize.Text(p.Received)}"));
            try
            {
                await catalog.InstallAsync(new FeedInstall(plugin.Version, plugin.Owners), progress, cancellation);
                installed++;
            }
            catch (Exception ex) when (ex is PluginFeedException or PluginInstallException)
            {
                log.Log($"[Plugins] {plugin.Name} was not installed: {ex.Message}");
                errors.Add($"{plugin.Name}: {ex.Message}");
            }
        }
        return new PluginInstallResult(installed, errors);
    }

    /// <summary>Reports on the thread that did the work, so that nothing arrives after it ended.</summary>
    private sealed class Immediate<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
