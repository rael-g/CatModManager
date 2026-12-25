using System;
using System.Collections.Generic;
using System.Globalization;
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
    private const int Md5Length = 32;

    private readonly NexusApiService _api;
    private readonly NexusInstalled _installed;
    private readonly Func<IReadOnlyList<ManagedGame>> _games;
    private readonly IPluginLogger _log;
    private readonly Func<object?> _statusView;

    public NexusDownloadSource(NexusApiService api, NexusInstalled installed,
        Func<IReadOnlyList<ManagedGame>> games, IPluginLogger log,
        Func<object?>? statusView = null)
    {
        _api = api;
        _installed = installed;
        _games = games;
        _log = log;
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

    public bool? IsFor(string reference, ManagedGame game) =>
        NexusReference.Domain(reference) is { } domain ? IsListFor(domain, game) : null;

    public bool? IsListFor(string domain, ManagedGame game)
    {
        var theirs = _api.GetDomainOverride(game.DefinitionId) ?? game.NexusDomain;
        return theirs == null ? null : string.Equals(theirs, domain, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<RecognisedFile>> RecogniseAsync(
        string md5, ManagedGame game, CancellationToken cancellation)
    {
        var domain = _api.GetDomainOverride(game.DefinitionId) ?? game.NexusDomain;
        if (domain == null || md5.Length != Md5Length || !md5.All(char.IsAsciiHexDigit)) return [];

        return (await _api.SearchByMd5Async(domain, md5.ToLowerInvariant(), cancellation))
            .Select(f => new RecognisedFile(NexusReference.Mod(domain, f.ModId, f.FileId), f.FileName))
            .ToList();
    }

    public async Task<DownloadAnswer> ResolveAsync(DownloadRequest request, CancellationToken cancellation)
    {
        var (key, expires) = ParseGrant(request.Grant);

        if (NexusReference.TryCollection(request.Reference, out var domain, out var slug, out var revision))
            return await ResolveCollectionAsync(request, domain, slug, revision, cancellation);

        if (!NexusReference.TryMod(request.Reference, out domain, out var modId, out var fileId))
            return new DownloadAnswer.Refused("This file cannot be downloaded again.");

        if (!_api.HasApiKey) return NoApiKey();

        var (name, version, group) = await DescribeAsync(domain, modId, fileId, cancellation);

        List<NexusDownloadLink> links;
        try
        {
            links = await _api.GetDownloadLinksAsync(domain, modId, fileId, key, expires, cancellation);
        }
        catch (NexusKeyRefusedException)
        {
            return KeyRefused();
        }
        catch (UnauthorizedAccessException)
        {
            return new DownloadAnswer.NeedsUser(
                $"https://www.nexusmods.com/{domain}/mods/{modId}?tab=files&file_id={fileId}&nmm=1");
        }

        if (links.Count == 0 || string.IsNullOrWhiteSpace(links[0].URI))
            return NoLinks();

        var fileName = NexusFileName.For(
            request.Name ?? name, modId, fileId, request.Version ?? version, links[0].URI);

        return new DownloadAnswer.Ready(links[0].URI, fileName) { Name = name, Version = version, Group = group };
    }

    public string? InstalledFolder(string reference)
    {
        var open = _games().FirstOrDefault(g => g.IsOpen)?.Id;

        return _installed.All()
            .Where(m => string.Equals(m.Installed.Origin.Reference, reference, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m => m.Installed.GameId == open)
            .Select(m => m.Installed.ModFolder)
            .FirstOrDefault(Directory.Exists);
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

    /// <summary>A collection is one file, which says how to recreate a profile.</summary>
    private async Task<DownloadAnswer> ResolveCollectionAsync(
        DownloadRequest request, string domain, string slug, int revision, CancellationToken cancellation)
    {
        if (!_api.HasApiKey) return NoApiKey();

        var (key, expires) = ParseGrant(request.Grant);
        List<NexusDownloadLink> links;
        try
        {
            links = await _api.GetCollectionLinksAsync(slug, revision, key, expires, cancellation);
        }
        catch (NexusKeyRefusedException)
        {
            return KeyRefused();
        }
        catch (UnauthorizedAccessException)
        {
            return new DownloadAnswer.NeedsUser($"https://www.nexusmods.com/games/{domain}/collections/{slug}");
        }

        if (links.Count == 0 || string.IsNullOrWhiteSpace(links[0].URI)) return NoLinks();

        var name = request.Name ?? slug;
        var version = revision.ToString(CultureInfo.InvariantCulture);
        return new DownloadAnswer.Ready(links[0].URI, NexusFileName.ForCollection(name, revision, links[0].URI))
        {
            Name = name, Version = version,
        };
    }

    private static DownloadAnswer NoApiKey() =>
        new DownloadAnswer.Refused("No API key. Click the 'Nexus' button to configure.");

    private static DownloadAnswer KeyRefused() => new DownloadAnswer.Refused(
        "Nexus refused the API key. Change it with the Nexus button at the top of the DOWNLOADS tab.");

    private static DownloadAnswer NoLinks() => new DownloadAnswer.Refused("No download links available.");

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
