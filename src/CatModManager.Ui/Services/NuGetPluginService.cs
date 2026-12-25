using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.Ui.Models;

namespace CatModManager.Ui.Services;

public class NuGetPluginService
{
    private const string SearchBase = "https://azuresearch-usnc.nuget.org/query";
    private const string Tag        = "cmm-plugin";

    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    private readonly PluginStore _store;
    private readonly ILogService _log;

    public NuGetPluginService(PluginStore store, ILogService log)
    {
        _store = store;
        _log = log;
    }


    /// <param name="query">User text (empty = show all CMM plugins).</param>
    /// <param name="sortBy">null = relevance, "totalDownloads", "lastEdited".</param>
    public async Task<(List<NuGetPackageEntry> Results, int TotalHits)> SearchAsync(
        string query,
        string? sortBy = null,
        int take = 20,
        int skip = 0,
        CancellationToken ct = default)
    {
        string q = string.IsNullOrWhiteSpace(query) ? Tag : $"{Tag} {query.Trim()}";
        string url = $"{SearchBase}?q={Uri.EscapeDataString(q)}&take={take}&skip={skip}&prerelease=false";
        if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={sortBy}";

        NuGetSearchResponse? response;
        try
        {
            response = await _http.GetFromJsonAsync<NuGetSearchResponse>(url, _json, ct);
        }
        catch (Exception ex)
        {
            _log.LogError("[NuGet] Search failed", ex);
            return (new List<NuGetPackageEntry>(), 0);
        }

        if (response == null) return (new List<NuGetPackageEntry>(), 0);

        var installed = _store.All().ToDictionary(p => p.Id, p => p.Version, StringComparer.OrdinalIgnoreCase);

        var entries = response.Data.Select(d =>
        {
            var entry = NuGetPackageEntry.FromData(d);
            if (installed.TryGetValue(d.Id, out var ver))
            {
                entry.IsInstalled = true;
                entry.InstalledVersion = ver;
            }
            return entry;
        }).ToList();

        return (entries, response.TotalHits);
    }

}
