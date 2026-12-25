using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;

namespace CatModManager.Tests.Support;

/// <summary>
/// The answers nuget.org would give about some packages, served to an <see cref="HttpClient"/> or written
/// to a folder for a server of static files.
/// </summary>
public sealed class FakeNuGet : HttpMessageHandler
{
    public sealed class Published
    {
        public required string Id { get; init; }
        public required string Version { get; init; }
        public string Range { get; set; } = "[0.1.0, 0.2.0)";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "Does something.";
        public string Authors { get; set; } = "Somebody";
        public string[] Owners { get; set; } = ["somebody"];
        public long Downloads { get; set; } = 1234;
        public bool Listed { get; set; } = true;
        public string? Deprecation { get; set; }
        public bool Vulnerable { get; set; }
        public byte[] Package { get; set; } = [];
        public string? Hash { get; set; }
    }

    private readonly List<Published> _published = [];

    public Uri Root { get; init; } = new("https://nuget.test/");

    public Uri Index => new(Root, "v3/index.json");

    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>While set, nothing is reached.</summary>
    public bool Offline { get; set; }

    /// <summary>Waited for before any answer.</summary>
    public Task Held { get; set; } = Task.CompletedTask;

    /// <summary>Answers of its own for some addresses.</summary>
    public Func<Uri, HttpResponseMessage?> Instead { get; set; } = _ => null;

    public PluginFeed Feed(bool loopbackHttp = false) => new(
        new HttpClient(this, disposeHandler: false), Index, new ProductInfoHeaderValue("CatModManager", "9.9.9"), loopbackHttp);

    public Published Publish(string id, string version, params string[] owners)
    {
        var published = new Published { Id = id, Version = version };
        if (owners.Length > 0) published.Owners = owners;
        _published.Add(published);
        return published;
    }

    /// <summary>Publishes a package file as what its nuspec says.</summary>
    public Published PublishFile(string path, params string[] owners)
    {
        var bytes = File.ReadAllBytes(path);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        using var nuspec = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec")).Open();
        var metadata = XDocument.Load(nuspec).Root!.Elements().First();
        string Value(string name) => metadata.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";

        var published = Publish(Value("id"), Value("version"), owners);
        published.Package = bytes;
        published.Title = Value("title");
        published.Description = Value("description");
        published.Authors = Value("authors");
        published.Range = (string?)metadata.Descendants().FirstOrDefault(e => e.Name.LocalName == "dependency")
            ?.Attribute("version") ?? "";
        return published;
    }

    public void Forget(string id) => _published.RemoveAll(p => p.Id == id);

    public void Write(string folder)
    {
        var addresses = _published.SelectMany(Addresses).Append("v3/index.json").Append("query").Distinct();
        foreach (var address in addresses)
        {
            var file = Path.Combine(folder, address);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Answer(new Uri(Root, address))!);
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        await Held.WaitAsync(cancellation);
        cancellation.ThrowIfCancellationRequested();
        Requests.Add(request);
        if (Offline) throw new HttpRequestException("No route to host.");

        var address = request.RequestUri!;
        var response = Instead(address) ?? (Answer(address) is { } body
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        response.RequestMessage ??= request;
        return response;
    }

    private static string Lower(Published p) => p.Id.ToLowerInvariant();

    private static IEnumerable<string> Addresses(Published p) =>
    [
        $"registration/{Lower(p)}/index.json",
        $"catalog/{Lower(p)}.{p.Version}.json",
        $"flat/{Lower(p)}/{p.Version}/{Lower(p)}.{p.Version}.nupkg",
    ];

    private byte[]? Answer(Uri address)
    {
        var path = address.AbsolutePath[Root.AbsolutePath.Length..];
        string At(string relative) => new Uri(Root, relative).AbsoluteUri;

        if (path == "v3/index.json")
            return Json(new
            {
                version = "3.0.0",
                resources = new[]
                {
                    Resource(At("query"), "SearchQueryService/3.5.0"),
                    Resource(At("registration/"), "RegistrationsBaseUrl/3.6.0"),
                    Resource(At("flat/"), "PackageBaseAddress/3.0.0"),
                },
            });
        if (path == "query") return Search(address);

        foreach (var published in _published)
        {
            var addresses = Addresses(published).ToArray();
            if (path == addresses[0])
                return Json(new
                {
                    items = new[]
                    {
                        new
                        {
                            items = _published.Where(p => p.Id == published.Id).Select(p => new
                            {
                                catalogEntry = new Dictionary<string, object?>
                                {
                                    ["@id"] = At(Addresses(p).ElementAt(1)),
                                    ["id"] = p.Id,
                                    ["version"] = p.Version,
                                    ["listed"] = p.Listed,
                                    ["deprecation"] = p.Deprecation == null ? null : new { message = p.Deprecation },
                                    ["vulnerabilities"] = p.Vulnerable
                                        ? new[] { new { advisoryUrl = "https://advisory.test/1", severity = "2" } }
                                        : null,
                                    ["dependencyGroups"] = new[]
                                    {
                                        new { dependencies = new[] { new { id = SharedLibraries.Sdk, range = p.Range } } },
                                    },
                                },
                                packageContent = At(Addresses(p).ElementAt(2)),
                            }),
                        },
                    },
                });
            if (path == addresses[1])
                return Json(new
                {
                    packageHashAlgorithm = "SHA512",
                    packageHash = published.Hash ?? Convert.ToBase64String(SHA512.HashData(published.Package)),
                });
            if (path == addresses[2]) return published.Package;
        }
        return null;
    }

    private byte[] Search(Uri address)
    {
        var parameters = address.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.ElementAtOrDefault(1) ?? ""));
        var query = parameters.GetValueOrDefault("q", "");

        bool Matches(Published p) => query.Split(':', 2) is ["packageid", var id]
            ? p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)
            : query.Split(':', 2) is ["owner", var owner]
                ? p.Owners.Contains(owner, StringComparer.OrdinalIgnoreCase)
                : (p.Id + " " + p.Description).Contains(query, StringComparison.OrdinalIgnoreCase);

        var found = _published.Where(p => p.Listed && Matches(p)).GroupBy(p => p.Id)
            .Select(g => g.OrderByDescending(p => p.Version, PluginVersions.Order).First())
            .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToList();
        var skip = int.Parse(parameters.GetValueOrDefault("skip", "0"));
        var take = int.Parse(parameters.GetValueOrDefault("take", "1000"));

        return Json(new
        {
            totalHits = found.Count,
            data = found.Skip(skip).Take(take).Select(p => new
            {
                id = p.Id,
                version = p.Version,
                title = p.Title.Length > 0 ? p.Title : p.Id,
                description = p.Description,
                authors = new[] { p.Authors },
                owners = p.Owners,
                totalDownloads = p.Downloads,
            }),
        });
    }

    private static Dictionary<string, string> Resource(string id, string type) => new() { ["@id"] = id, ["@type"] = type };

    private static byte[] Json(object value) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value));
}
