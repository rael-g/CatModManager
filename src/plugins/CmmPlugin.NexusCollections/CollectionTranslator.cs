using System.Text.Json;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusCollections;

public static class CollectionTranslator
{
    private const string NexusSource = "nexus";
    private const string BethesdaTools = "CmmPlugin.BethesdaTools";
    private const string PluginOrderKey = "order";
    private const int MaxName = 255;
    private const int MaxText = 8192;
    private const int MaxFileName = 200;

    /// <param name="game">The game the recipe is for: a collection names only its Nexus domain.</param>
    /// <param name="log">Receives what the author of the collection asked for and cannot be had.</param>
    public static RecipeReading Translate(CollectionManifest manifest, RecipeGame game, Action<string> log)
    {
        var files = new List<RecipeAttachment>();
        var bundled = new Dictionary<string, string>(StringComparer.Ordinal);

        // The mod list puts what is installed last on top.
        var mods = InstallOrder(manifest, log)
            .Reverse()
            .Select(i => Mod(manifest.Mods[i], i, manifest.Domain, files, bundled))
            .ToList();

        var recipe = new Recipe
        {
            Game = game,
            Instructions = Text(manifest.Instructions),
            Mods = mods,
            PluginData = PluginData(manifest.Plugins),
            NotApplied = manifest.Extras.Select(e => new RecipeNotApplied(Named(e.Kind),
                    e.Mods.Where(i => i >= 0 && i < manifest.Mods.Count)
                        .Select(i => Name(manifest.Mods[i], i)).Distinct().ToList()))
                .Concat(manifest.Unread.Select(part => new RecipeNotApplied(Cut($"The collection's '{part}'", MaxText), [])))
                .ToList(),
        };
        return new RecipeReading(recipe, files);
    }

    private static string Name(CollectionMod mod, int position) =>
        string.IsNullOrWhiteSpace(mod.Name) ? $"Mod {position + 1}" : Cut(mod.Name, MaxName);

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    private static string? Text(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : Cut(text, MaxText);

    private static RecipeMod Mod(CollectionMod mod, int position, string domain,
        List<RecipeAttachment> files, Dictionary<string, string> bundled) => new()
    {
        Name = Name(mod, position),
        Version = Cut(mod.Version, MaxName),
        Optional = mod.Optional,
        Instructions = Text(mod.Instructions),
        Packages = [Package(mod, position, domain, files, bundled)],
    };

    private static RecipePackageEntry Package(CollectionMod mod, int position, string domain,
        List<RecipeAttachment> files, Dictionary<string, string> bundled)
    {
        var source = mod.Source;
        var md5 = source.Md5 is { Length: 32 } hash && hash.All(char.IsAsciiHexDigit) ? hash : null;
        long? size = source.Size > 0 ? source.Size : null;
        var entry = new RecipePackageEntry
        {
            Contents = mod.Files,
            Choices = mod.Choices?.ToChoices(),
            File = md5 != null || size != null
                ? new RecipePackageFile(FileName(source.FileName ?? mod.Name), size, Md5: md5)
                : null,
        };

        switch (source)
        {
            case CollectionSource.NexusFile nexus:
                var of = string.IsNullOrEmpty(nexus.Domain) ? domain : nexus.Domain;
                return entry with
                {
                    Origin = of.Length > 0 && nexus.ModId > 0 && nexus.FileId > 0
                        ? new ModOrigin(NexusSource, $"{of.ToLowerInvariant()}/mods/{nexus.ModId}/files/{nexus.FileId}")
                        : null,
                };

            case CollectionSource.Bundled package:
                if (!bundled.TryGetValue(package.Path, out var inside))
                {
                    bundled[package.Path] = inside = $"{RecipeAttachment.LocalFolder}{position}.zip";
                    files.Add(new RecipeAttachment(inside, package.Path));
                }
                return entry with
                {
                    File = new RecipePackageFile(FileName(package.FileName ?? mod.Name), size, package.Sha256),
                    LocalFile = inside,
                    Result = package.Result,
                    Contents = package.Result == null ? mod.Files : null,
                };

            case CollectionSource.Elsewhere elsewhere:
                var url = Uri.TryCreate(elsewhere.Url, UriKind.Absolute, out var parsed)
                          && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
                    ? elsewhere.Url
                    : null;
                return entry with
                {
                    Page = url != null || !string.IsNullOrWhiteSpace(elsewhere.Instructions)
                        ? new RecipePage(url, Cut(elsewhere.Instructions, MaxText))
                        : null,
                };

            default:
                return entry;
        }
    }

    private static string FileName(string name)
    {
        var clean = Cut(PortableFileName.Clean(name), MaxFileName).Trim();
        return clean.Length > 0 ? clean : "package";
    }

    private static Dictionary<string, IReadOnlyDictionary<string, string>> PluginData(
        IReadOnlyList<CollectionPlugin> plugins) =>
        plugins.Count == 0
            ? []
            : new()
            {
                [BethesdaTools] = new Dictionary<string, string>
                {
                    [PluginOrderKey] = JsonSerializer.Serialize(new { Plugins = plugins }),
                },
            };

    private static string Named(ExtraKind kind) => kind switch
    {
        ExtraKind.LootRules => "LOOT rules",
        ExtraKind.IniTweaks => "INI tweaks",
        ExtraKind.Tools => "Tools",
        ExtraKind.BinaryPatches => "Binary patches",
        ExtraKind.FileOverrides => "File overrides",
        ExtraKind.ModTypes => "Mod types",
        ExtraKind.ConflictRules => "Conflict rules",
        ExtraKind.ProvidesRules => "Provides rules",
        _ => "Rules of an unknown type",
    };

    /// <summary>
    /// The order the rules ask for, as positions in the manifest. Where they leave a choice the
    /// manifest's order stands, as it does among mods whose rules form a cycle.
    /// </summary>
    private static IEnumerable<int> InstallOrder(CollectionManifest manifest, Action<string> log)
    {
        int count = manifest.Mods.Count;
        var after = Enumerable.Range(0, count).Select(_ => new List<int>()).ToArray();
        var before = Enumerable.Range(0, count).Select(_ => new List<int>()).ToArray();
        foreach (var rule in manifest.Rules)
        {
            if (rule.Mod < 0 || rule.Mod >= count || rule.Other < 0 || rule.Other >= count || rule.Mod == rule.Other)
                continue;

            var (first, second) = rule.Before ? (rule.Mod, rule.Other) : (rule.Other, rule.Mod);
            after[first].Add(second);
            before[second].Add(first);
        }

        var group = Cycles(after, before);
        var members = Enumerable.Range(0, count).ToLookup(i => group[i]);
        var waiting = new Dictionary<int, int>();
        foreach (var each in members)
        {
            waiting[each.Key] = each.Sum(i => before[i].Count(earlier => group[earlier] != each.Key));
            if (each.Count() > 1)
                log("The collection's rules go in a circle, so these keep the order it lists them in: " +
                    string.Join(", ", each.Select(i => manifest.Mods[i].Name)));
        }

        var ready = new PriorityQueue<int, int>();
        foreach (var each in members.Where(g => waiting[g.Key] == 0)) ready.Enqueue(each.Key, each.First());

        var order = new List<int>(count);
        while (ready.TryDequeue(out var next, out _))
        {
            foreach (var i in members[next])
            {
                order.Add(i);
                foreach (var later in after[i].Where(later => group[later] != next))
                    if (--waiting[group[later]] == 0) ready.Enqueue(group[later], members[group[later]].First());
            }
        }
        return order;
    }

    /// <summary>
    /// A group for each mod, shared by those whose rules lead from each to the other. Without
    /// recursion, for a manifest may chain any number of mods.
    /// </summary>
    private static int[] Cycles(List<int>[] after, List<int>[] before)
    {
        var finished = new List<int>(after.Length);
        var seen = new bool[after.Length];
        var path = new Stack<(int Mod, int Next)>();
        for (int start = 0; start < after.Length; start++)
        {
            if (seen[start]) continue;
            seen[start] = true;
            path.Push((start, 0));
            while (path.TryPop(out var at))
            {
                if (at.Next == after[at.Mod].Count)
                {
                    finished.Add(at.Mod);
                    continue;
                }

                path.Push((at.Mod, at.Next + 1));
                int to = after[at.Mod][at.Next];
                if (seen[to]) continue;
                seen[to] = true;
                path.Push((to, 0));
            }
        }

        var group = Enumerable.Repeat(-1, after.Length).ToArray();
        var pending = new Stack<int>();
        for (int i = finished.Count - 1; i >= 0; i--)
        {
            int root = finished[i];
            if (group[root] >= 0) continue;
            group[root] = root;
            pending.Push(root);
            while (pending.TryPop(out var mod))
                foreach (var earlier in before[mod].Where(earlier => group[earlier] < 0))
                {
                    group[earlier] = root;
                    pending.Push(earlier);
                }
        }
        return group;
    }
}
