using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Core.Plugins.Feed;

/// <summary>
/// The part of the protocol of nuget.org that finds and fetches plugins. Every address comes from the
/// service index or from what it leads to, and only https is followed.
/// </summary>
/// <param name="http">Sends the requests. It is best made to follow no redirect of its own.</param>
/// <param name="index">The address of the service index.</param>
/// <param name="agent">The name and version of the application, which is all that is said of the user.</param>
/// <param name="loopbackHttp">Also follows plain http to this computer, for a server made here.</param>
public sealed class PluginFeed(HttpClient http, Uri index, ProductInfoHeaderValue agent, bool loopbackHttp = false)
{
    private const int MostRedirects = 5;
    private const int MostAnswerBytes = 32 * 1024 * 1024;

    private const string Search = "SearchQueryService/3.5.0";
    private const string Registrations = "RegistrationsBaseUrl/3.6.0";

    private IReadOnlyDictionary<string, Uri>? _resources;

    /// <summary>How long an answer, or the next piece of a download, is waited for.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(30);

    public long MostDownloadBytes { get; init; } = 512L * 1024 * 1024;

    /// <exception cref="PluginFeedException"/>
    public async Task<FeedPage> SearchAsync(string query, int skip, int take, CancellationToken cancellation)
    {
        var address = new UriBuilder(await ResourceAsync(Search, cancellation))
        {
            Query = $"q={Uri.EscapeDataString(query)}&packageType={PluginPackage.PackageType}"
                    + $"&skip={skip}&take={take}&prerelease=true&semVerLevel=2.0.0",
        };
        var answer = await GetJsonAsync(address.Uri, cancellation) ?? throw Unexpected();
        return Read(() => new FeedPage(
            answer["data"]!.AsArray().Select(found => new FeedPlugin(
                (string)found!["id"]!,
                (string?)found["version"] ?? "",
                (string?)found["description"] ?? "",
                Names(found["authors"]),
                Names(found["owners"]),
                (long?)found["totalDownloads"] ?? 0,
                OneLine((string?)found["title"]))).ToList(),
            (int?)answer["totalHits"] ?? 0));
    }

    /// <summary>The plugin with exactly this id, or null when the search knows none.</summary>
    /// <exception cref="PluginFeedException"/>
    public async Task<FeedPlugin?> FindAsync(string id, CancellationToken cancellation) =>
        (await SearchAsync("packageid:" + id, 0, 20, cancellation)).Plugins
            .FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every published version, or null when nuget.org has no package of this id.</summary>
    /// <exception cref="PluginFeedException"/>
    public async Task<IReadOnlyList<FeedVersion>?> VersionsAsync(string id, CancellationToken cancellation)
    {
        var registrations = (await ResourceAsync(Registrations, cancellation)).AbsoluteUri.TrimEnd('/');
        var address = new Uri($"{registrations}/{Uri.EscapeDataString(id.ToLowerInvariant())}/index.json");
        if (await GetJsonAsync(address, cancellation) is not { } registration) return null;

        var versions = new List<FeedVersion>();
        foreach (var page in Read(() => registration["items"]!.AsArray().ToList()))
        {
            var leaves = page!["items"] ?? (await GetJsonAsync(Read(() => new Uri((string)page["@id"]!)), cancellation))?["items"];
            versions.AddRange(Read(() => leaves!.AsArray().Select(leaf => Version(id, leaf!)).OfType<FeedVersion>().ToList()));
        }
        return versions;
    }

    /// <returns>The base64 SHA-512 nuget.org publishes for the package.</returns>
    /// <exception cref="PluginFeedException">It publishes none, or could not be asked.</exception>
    public async Task<string> PublishedHashAsync(FeedVersion version, CancellationToken cancellation)
    {
        var details = await GetJsonAsync(Read(() => new Uri(version.Details)), cancellation) ?? throw Unexpected();
        return Read(() => (string?)details["packageHashAlgorithm"] == "SHA512" && (string?)details["packageHash"] is { } hash
            ? hash
            : throw new PluginFeedException($"nuget.org publishes no SHA-512 for {version.Id} {version.Version}."));
    }

    /// <summary>Writes the package to the file, which the caller deletes, whatever happens.</summary>
    /// <exception cref="PluginFeedException"/>
    public async Task DownloadAsync(
        FeedVersion version, string file, IProgress<FeedProgress>? progress, CancellationToken cancellation)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        await Reaching(async () =>
        {
            waiting.CancelAfter(Patience);
            using var response = await SendAsync(Read(() => new Uri(version.Package)), waiting.Token);
            if (!response.IsSuccessStatusCode) throw Refused(response.StatusCode);

            var total = response.Content.Headers.ContentLength;
            if (total > MostDownloadBytes) throw TooLarge();

            await using var from = await response.Content.ReadAsStreamAsync(waiting.Token);
            await using var to = new FileStream(file, FileMode.Create, FileAccess.Write);
            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await from.ReadAsync(buffer, waiting.Token)) > 0)
            {
                waiting.CancelAfter(Patience);
                received += read;
                if (received > MostDownloadBytes) throw TooLarge();
                await to.WriteAsync(buffer.AsMemory(0, read), cancellation);
                progress?.Report(new FeedProgress(received, total));
            }
            return true;
        }, cancellation);
    }

    private static PluginFeedException TooLarge() => new("The package is too large.");

    private static PluginFeedException Unexpected(Exception? inner = null) =>
        new("nuget.org answered something CMM does not understand.", inner);

    private static PluginFeedException Refused(HttpStatusCode status) =>
        (int)status >= 500
            ? new PluginFeedException(PluginFeedException.Unreachable)
            : new PluginFeedException($"nuget.org answered {(int)status}.");

    private static T Read<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is not (PluginFeedException or OutOfMemoryException))
        {
            throw Unexpected(ex);
        }
    }

    private static IReadOnlyList<string> Names(JsonNode? node) => node switch
    {
        JsonArray several => several.Select(n => (string?)n ?? "").Where(n => n.Length > 0).ToList(),
        JsonValue one when (string?)one is { Length: > 0 } name => [name],
        _ => [],
    };

    private static string OneLine(string? text) =>
        string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static FeedVersion? Version(string id, JsonNode leaf)
    {
        var entry = leaf["catalogEntry"]!;
        if (PluginPackage.Normalized((string)entry["version"]!) is not { } version) return null;

        var range = (entry["dependencyGroups"] as JsonArray ?? [])
            .SelectMany(group => group!["dependencies"] as JsonArray ?? [])
            .FirstOrDefault(d => string.Equals((string?)d!["id"], SharedLibraries.Sdk, StringComparison.OrdinalIgnoreCase));

        var deprecation = entry["deprecation"] is { } deprecated
            ? (string?)deprecated["message"] ?? string.Join(", ", Names(deprecated["reasons"]))
            : null;

        return new FeedVersion(
            (string?)entry["id"] ?? id,
            version,
            (string?)range?["range"] ?? "",
            (bool?)entry["listed"] ?? true,
            deprecation,
            (entry["vulnerabilities"] as JsonArray ?? []).Select(v => (string?)v!["advisoryUrl"] ?? "").ToList(),
            (string?)leaf["packageContent"] ?? "",
            (string)entry["@id"]!);
    }

    private async Task<Uri> ResourceAsync(string type, CancellationToken cancellation)
    {
        if (_resources == null)
        {
            var answer = await GetJsonAsync(index, cancellation) ?? throw new PluginFeedException(PluginFeedException.Unreachable);
            _resources = Read(() => answer["resources"]!.AsArray()
                .GroupBy(r => (string)r!["@type"]!)
                .ToDictionary(g => g.Key, g => new Uri((string)g.First()!["@id"]!)));
        }
        return _resources.TryGetValue(type, out var address) ? address : throw Unexpected();
    }

    /// <summary>Null when there is nothing at the address.</summary>
    private async Task<JsonNode?> GetJsonAsync(Uri address, CancellationToken cancellation)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        waiting.CancelAfter(Patience);
        return await Reaching(async () =>
        {
            using var response = await SendAsync(address, waiting.Token);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw Refused(response.StatusCode);

            await using var content = await response.Content.ReadAsStreamAsync(waiting.Token);
            var answer = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(buffer, waiting.Token)) > 0)
            {
                if (answer.Length + read > MostAnswerBytes) throw Unexpected();
                answer.Write(buffer, 0, read);
            }
            return Read(() => JsonNode.Parse(answer.ToArray()) ?? throw Unexpected());
        }, cancellation);
    }

    private static async Task<T> Reaching<T>(Func<Task<T>> work, CancellationToken cancellation)
    {
        try { return await work(); }
        catch (Exception ex) when (ex is HttpRequestException or IOException
                                   || ex is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new PluginFeedException(PluginFeedException.Unreachable, ex);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(Uri address, CancellationToken cancellation)
    {
        for (var redirects = 0; ; redirects++)
        {
            Allow(address);
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.Add(agent);
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);

            // A handler that followed a redirect of its own leaves here where it arrived.
            if (response.RequestMessage?.RequestUri is { } arrived) Allow(arrived);

            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)
                || response.Headers.Location is not { } next)
                return response;

            response.Dispose();
            if (redirects == MostRedirects) throw Unexpected();
            address = new Uri(address, next);
        }
    }

    private void Allow(Uri address)
    {
        if (address.Scheme == Uri.UriSchemeHttps) return;
        if (loopbackHttp && address.Scheme == Uri.UriSchemeHttp && address.IsLoopback) return;
        throw new PluginFeedException($"CMM only follows https, and was sent to {address.GetLeftPart(UriPartial.Authority)}.");
    }
}
