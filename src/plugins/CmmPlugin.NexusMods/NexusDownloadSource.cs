using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

/// <summary>Teaches CMM to download from Nexus Mods.</summary>
internal sealed class NexusDownloadSource : IDownloadSource
{
    public const string SourceId = "nexus";
    private const string Scheme = "nxm";
    private const string Uncategorized = "Uncategorized";

    private readonly NexusApiService _api;
    private readonly NexusModTrackingService _tracking;
    private readonly IModManagerState _state;
    private readonly IPluginLogger _log;
    private readonly NexusCollectionResolver _resolver;
    private readonly Func<object?> _statusView;

    // A file of a collection takes its file name from Nexus, whatever the collection calls it.
    private readonly HashSet<string> _fromCollections = new();

    public NexusDownloadSource(NexusApiService api, NexusModTrackingService tracking,
        IModManagerState state, IPluginLogger log, Func<object?>? statusView = null)
    {
        _api = api;
        _tracking = tracking;
        _state = state;
        _log = log;
        _resolver = new NexusCollectionResolver(api, log);
        _statusView = statusView ?? (() => null);
    }

    public string Id => SourceId;
    public string DisplayName => "Nexus Mods";
    public IReadOnlyList<string> LinkSchemes { get; } = [Scheme];

    public DownloadRequest? Read(string link)
    {
        if (!link.StartsWith(Scheme + "://", StringComparison.OrdinalIgnoreCase)) return null;

        if (NxmCollectionLink.TryParse(link) is { } collection)
            return new DownloadRequest(SourceId,
                NexusReference.Collection(collection.GameDomain, collection.Slug, collection.Revision))
            {
                Grant = Grant(collection.Key, collection.Expires)
            };

        if (NxmLink.TryParse(link) is not { ModId: > 0, FileId: > 0 } mod) return null;

        return new DownloadRequest(SourceId, NexusReference.Mod(mod.GameDomain, mod.ModId, mod.FileId))
        {
            Grant = Grant(mod.Key, mod.Expires)
        };
    }

    public bool? IsFor(string reference, ManagedGame game)
    {
        if (NexusReference.Domain(reference) is not { } domain) return null;

        // A domain the user picked by hand is stored by game definition, known only for the open game.
        var theirs = (game.IsOpen ? _api.GetDomainOverride(_state.GameId) : null) ?? game.NexusDomain;
        return theirs == null ? null : string.Equals(theirs, domain, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<DownloadAnswer> ResolveAsync(DownloadRequest request, CancellationToken cancellation)
    {
        var (key, expires) = ParseGrant(request.Grant);

        if (NexusReference.TryCollection(request.Reference, out var domain, out var slug, out var revision))
            return await ResolveCollectionAsync(
                new NxmCollectionLink(domain, slug, revision, key, expires, null), cancellation);

        if (!NexusReference.TryMod(request.Reference, out domain, out var modId, out var fileId))
            return new DownloadAnswer.Refused("This file cannot be downloaded again.");

        if (!_api.HasApiKey)
            return new DownloadAnswer.Refused("No API key. Click the 'Nexus' button to configure.");

        var (name, version, group) = await DescribeAsync(domain, modId, fileId, cancellation);

        List<NexusDownloadLink> links;
        try
        {
            links = await _api.GetDownloadLinksAsync(domain, modId, fileId, key, expires, cancellation);
        }
        catch (UnauthorizedAccessException)
        {
            return new DownloadAnswer.NeedsUser(
                $"https://www.nexusmods.com/{domain}/mods/{modId}?tab=files&file_id={fileId}&nmm=1");
        }

        if (links.Count == 0 || string.IsNullOrWhiteSpace(links[0].URI))
            return new DownloadAnswer.Refused("No download links available.");

        bool fromCollection;
        lock (_fromCollections) fromCollection = _fromCollections.Contains(request.Reference);
        var fileName = NexusFileName.For(
            (fromCollection ? null : request.Name) ?? name, modId, fileId,
            (fromCollection ? null : request.Version) ?? version, links[0].URI);

        return new DownloadAnswer.Ready(links[0].URI, fileName) { Name = name, Version = version, Group = group };
    }

    public string? InstalledFolder(string reference)
    {
        if (!NexusReference.TryMod(reference, out _, out var modId, out var fileId)) return null;

        var folder = _tracking.GetEntryByModIdAndFileId(modId, fileId)?.ModFolderPath;
        return Directory.Exists(folder) ? folder : null;
    }

    public object? CreateStatusView() => _statusView();

    /// <summary>Best effort: what cannot be read does not stop the download.</summary>
    private async Task<(string Name, string Version, string Group)> DescribeAsync(
        string domain, int modId, int fileId, CancellationToken cancellation)
    {
        var details = await _api.GetModDetailsAsync(domain, modId, cancellation);
        cancellation.ThrowIfCancellationRequested();
        if (details == null) return ($"Nexus Mod #{modId}", "", Uncategorized);

        var category = await _api.ResolveCategoryAsync(domain, details.CategoryId, cancellation);
        var file = (await _api.GetFilesAsync(domain, modId, cancellation))
            .Files.FirstOrDefault(f => f.FileId == fileId);
        cancellation.ThrowIfCancellationRequested();

        return (string.IsNullOrWhiteSpace(file?.Name) ? details.Name : file!.Name,
                string.IsNullOrEmpty(file?.Version) ? details.Version : file!.Version,
                string.IsNullOrEmpty(category) ? Uncategorized : category);
    }

    private async Task<DownloadAnswer> ResolveCollectionAsync(
        NxmCollectionLink link, CancellationToken cancellation)
    {
        if (!_api.HasApiKey)
            return new DownloadAnswer.Refused("No API key. Click the 'Nexus' button to configure.");

        var resolved = await _resolver.ResolveAsync(link, _log.Log, cancellation);
        if (resolved.Mods.Count == 0)
            return new DownloadAnswer.Refused("The collection was not found or is empty.");

        var requests = resolved.Mods.Select(mod =>
            new DownloadRequest(SourceId, NexusReference.Mod(mod.Domain, mod.ModId, mod.FileId))
            {
                Name = mod.Name.Length > 0 ? mod.Name : null,
                Version = mod.Version.Length > 0 ? mod.Version : null,
                FomodPreset = mod.FomodPreset
            }).ToList();

        lock (_fromCollections)
            _fromCollections.UnionWith(requests.Select(r => r.Reference));

        return new DownloadAnswer.Expands(requests);
    }

    private static string? Grant(string? key, string? expires) =>
        key == null && expires == null
            ? null
            : $"key={Uri.EscapeDataString(key ?? "")}&expires={Uri.EscapeDataString(expires ?? "")}";

    private static (string? Key, string? Expires) ParseGrant(string? grant)
    {
        if (grant == null) return (null, null);

        var query = System.Web.HttpUtility.ParseQueryString(grant);
        return (query["key"], query["expires"]);
    }
}
