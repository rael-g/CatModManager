using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusCollections;

/// <summary>
/// Reads an extracted collection. Whatever is not of the expected type counts as absent: only a
/// collection with no mod at all is refused.
/// </summary>
public sealed class CollectionManifestReader
{
    private const string ManifestName = "collection.json";
    private const string BundledFolder = "bundled";
    private const string IniTweaksFolder = "Ini Tweaks";
    private const long MaxManifestBytes = 32 << 20;
    private const int Md5Length = 32;

    private static readonly DateTimeOffset ZipTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly string[] Known =
        ["info", "mods", "modRules", "plugins", "pluginRules", "tools", "collectionConfig"];

    private readonly string _folder;
    private readonly string _workFolder;
    private readonly Action<string> _log;
    private readonly Dictionary<ExtraKind, SortedSet<int>> _extras = [];
    private readonly Dictionary<string, CollectionSource.Bundled?> _packed = new(StringComparer.Ordinal);

    private ILookup<string, DirectoryInfo>? _bundledFolders;

    private CollectionManifestReader(string folder, string workFolder, Action<string> log) =>
        (_folder, _workFolder, _log) = (folder, workFolder, log);

    public static bool IsCollection(string folder)
    {
        using var document = Open(folder);
        return document is { RootElement.ValueKind: JsonValueKind.Object }
               && document.RootElement.TryGetProperty("mods", out var mods) && mods.ValueKind == JsonValueKind.Array
               && document.RootElement.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object
               && info.TryGetProperty("domainName", out var domain) && domain.ValueKind == JsonValueKind.String
               && !string.IsNullOrWhiteSpace(domain.GetString());
    }

    /// <param name="workFolder">Where the packages of the bundled mods are made.</param>
    /// <param name="log">Receives what was ignored.</param>
    /// <exception cref="InvalidDataException">There is no mod to read.</exception>
    public static CollectionManifest Read(string folder, string workFolder, Action<string> log)
    {
        using var document = Open(folder);
        if (document is not { RootElement.ValueKind: JsonValueKind.Object })
            throw new InvalidDataException("This collection cannot be read.");

        return new CollectionManifestReader(folder, workFolder, log).Manifest(document.RootElement);
    }

    private static JsonDocument? Open(string folder)
    {
        var file = new FileInfo(Path.Combine(folder, ManifestName));
        if (!file.Exists || IsLink(file) || file.Length > MaxManifestBytes) return null;

        try
        {
            using var stream = file.OpenRead();
            return JsonDocument.Parse(stream);
        }
        catch (JsonException) { return null; }
    }

    private CollectionManifest Manifest(JsonElement root)
    {
        const string where = "the collection";
        var info = Field(root, "info", JsonValueKind.Object, where);
        var entries = Objects(root, "mods", where);
        if (entries.Count == 0) throw new InvalidDataException("This collection lists no mod that can be read.");

        var keys = new List<ModKeys>();
        var mods = entries.Select((entry, i) => Mod(entry, i, keys)).ToList();
        var rules = Rules(root, keys);

        if (HasAny(root, "tools")) Note(ExtraKind.Tools);
        if (Field(root, "pluginRules", JsonValueKind.Object, where) is { } loot
            && (HasAny(loot, "plugins") || HasAny(loot, "groups")))
            Note(ExtraKind.LootRules);
        if (HasIniTweaks()) Note(ExtraKind.IniTweaks);

        return new CollectionManifest
        {
            Domain = info is { } about ? Text(about, "domainName", "the information") ?? "" : "",
            Instructions = info is { } notes ? Text(notes, "installInstructions", "the information") : null,
            Mods = mods,
            Rules = rules,
            Plugins = Plugins(root),
            Extras = _extras.OrderBy(e => e.Key).Select(e => new CollectionExtra(e.Key, [.. e.Value])).ToList(),
            Unread = [.. Unknown(root, Known), .. UnknownConfiguration(root)],
        };
    }

    private static IEnumerable<string> Unknown(JsonElement of, IReadOnlyCollection<string> known) =>
        of.EnumerateObject().Where(p => !IsEmpty(p.Value)).Select(p => p.Name).Except(known);

    /// <summary>An import always makes a new profile, so that recommendation is already met.</summary>
    private IEnumerable<string> UnknownConfiguration(JsonElement root) =>
        Field(root, "collectionConfig", JsonValueKind.Object, "the collection") is { } config
            ? Unknown(config, ["recommendNewProfile"]).Select(name => $"collectionConfig.{name}")
            : [];

    private sealed record ModKeys(string? Tag, string? Md5, string? FileId, string? LogicalName, string? Expression);

    private CollectionMod Mod(JsonElement entry, int position, List<ModKeys> keys)
    {
        var name = Text(entry, "name", $"mod {position + 1}") ?? "";
        var where = name.Length > 0 ? $"'{name}'" : $"mod {position + 1}";
        var source = Field(entry, "source", JsonValueKind.Object, where) ?? default;

        var md5 = Text(source, "md5", where);
        var size = Number(source, "fileSize", where);
        var modId = Number(source, "modId", where);
        var fileId = Number(source, "fileId", where);
        var logical = Text(source, "logicalFilename", where);
        var expression = Text(source, "fileExpression", where);
        keys.Add(new ModKeys(Text(source, "tag", where), md5, fileId?.ToString(), logical, expression));

        if (HasAny(entry, "patches")) Note(ExtraKind.BinaryPatches, position);
        if (HasAny(entry, "fileOverrides")) Note(ExtraKind.FileOverrides, position);
        if (Field(entry, "details", JsonValueKind.Object, where) is { } details
            && !string.IsNullOrWhiteSpace(Text(details, "type", where)))
            Note(ExtraKind.ModTypes, position);

        var type = Text(source, "type", where)?.ToLowerInvariant();
        CollectionSource kind = type switch
        {
            "nexus" => new CollectionSource.NexusFile(
                Text(entry, "domainName", where) ?? Text(source, "gameDomain", where) ?? "",
                modId is > 0 and <= int.MaxValue ? (int)modId.Value : 0,
                fileId ?? 0),
            "bundle" => Bundled(expression, where) ?? (CollectionSource)new CollectionSource.Elsewhere(
                null, "The collection does not hold the files of this mod."),
            "direct" or "browse" or "manual" => Elsewhere(Text(source, "url", where), Text(source, "instructions", where)),
            _ => new CollectionSource.Elsewhere(null, "The collection does not say where to get this mod."),
        };
        if (kind is not CollectionSource.Bundled)
            kind = kind with { Md5 = md5, Size = size, FileName = expression ?? logical };

        return new CollectionMod(name, Text(entry, "version", where) ?? "", kind)
        {
            Optional = Flag(entry, "optional", where) ?? false,
            Instructions = Text(entry, "instructions", where),
            Choices = Choices(entry, where),
            Files = kind is CollectionSource.Bundled ? null : Files(entry, where),
        };
    }

    private static CollectionSource.Elsewhere Elsewhere(string? url, string? instructions) =>
        string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(instructions)
            ? new CollectionSource.Elsewhere(null, "The collection does not say where to get this mod.")
            : new CollectionSource.Elsewhere(url, instructions ?? "");

    private FomodPreset? Choices(JsonElement entry, string where)
    {
        if (Field(entry, "choices", JsonValueKind.Object, where) is not { } choices
            || !string.Equals(Text(choices, "type", where), "fomod", StringComparison.OrdinalIgnoreCase))
            return null;

        return new FomodPreset
        {
            Steps = Objects(choices, "options", where).Select(step => new FomodPresetStep
            {
                Name = Text(step, "name", where) ?? "",
                Groups = Objects(step, "groups", where).Select(group => new FomodPresetGroup
                {
                    Name = Text(group, "name", where) ?? "",
                    Options = Objects(group, "choices", where)
                        .Select(c => new FomodPresetOption(
                            (int)Math.Clamp(Number(c, "idx", where) ?? -1, -1, int.MaxValue),
                            Text(c, "name", where) ?? ""))
                        .ToList(),
                }).ToList(),
            }).ToList(),
        };
    }

    /// <summary>A list is a result only when every file of it has a path in the mod folder and a hash.</summary>
    private IReadOnlyList<RecipeContentFile>? Files(JsonElement entry, string where)
    {
        if (Field(entry, "hashes", JsonValueKind.Array, where) is not { } list) return null;

        var files = new List<RecipeContentFile>();
        foreach (var item in list.EnumerateArray())
        {
            var path = item.ValueKind == JsonValueKind.Object ? Text(item, "path", where) : null;
            var md5 = item.ValueKind == JsonValueKind.Object ? Text(item, "md5", where) : null;
            if (path == null || !Stays(path) || md5 is not { Length: Md5Length } || !md5.All(char.IsAsciiHexDigit))
            {
                _log($"The list of files of {where} is incomplete, so it is not used.");
                return null;
            }
            files.Add(new RecipeContentFile(path, md5));
        }
        return files.Count > 0 ? files : null;
    }

    private static bool Stays(string path)
    {
        var portable = path.Replace('\\', '/');
        return portable.Length > 0 && !portable.StartsWith('/') && !portable.Contains('\0')
               && !(portable.Length > 1 && portable[1] == ':') && !portable.Split('/').Contains("..");
    }

    private List<CollectionRule> Rules(JsonElement root, List<ModKeys> keys)
    {
        var by = new Func<ModKeys, string?>[]
        {
            k => k.Tag, k => k.Md5?.ToLowerInvariant(), k => k.FileId, k => k.LogicalName, k => k.Expression,
        }.Select(key => Enumerable.Range(0, keys.Count).Where(i => !string.IsNullOrEmpty(key(keys[i])))
            .ToLookup(i => key(keys[i])!, StringComparer.Ordinal)).ToList();

        int? Find(JsonElement rule, string side)
        {
            const string where = "a rule";
            if (Field(rule, side, JsonValueKind.Object, where) is not { } reference) return null;
            var repo = Field(reference, "repo", JsonValueKind.Object, where) ?? default;
            string?[] wanted =
            [
                Text(reference, "tag", where),
                Text(reference, "fileMD5", where)?.ToLowerInvariant(),
                Text(repo, "fileId", where),
                Text(reference, "logicalFileName", where),
                Text(reference, "fileExpression", where),
            ];
            for (int i = 0; i < wanted.Length; i++)
                if (!string.IsNullOrEmpty(wanted[i]) && by[i][wanted[i]!].Take(2).ToList() is [var only])
                    return only;
            return null;
        }

        var rules = new List<CollectionRule>();
        foreach (var rule in Objects(root, "modRules", "the collection"))
        {
            var type = Text(rule, "type", "a rule")?.ToLowerInvariant();
            if (type is "requires" or "recommends") continue;

            if (type == null || Find(rule, "source") is not { } first || Find(rule, "reference") is not { } second)
            {
                _log($"A '{type}' rule does not say clearly which mods it is for, so it is ignored.");
                continue;
            }

            if (type is "before" or "after") rules.Add(new CollectionRule(first, type == "before", second));
            else
            {
                var kind = type switch
                {
                    "conflicts" => ExtraKind.ConflictRules,
                    "provides" => ExtraKind.ProvidesRules,
                    _ => ExtraKind.UnknownRules,
                };
                Note(kind, first);
                Note(kind, second);
            }
        }
        return rules;
    }

    private List<CollectionPlugin> Plugins(JsonElement root) =>
        Objects(root, "plugins", "the collection")
            .Select(p => (Name: Text(p, "name", "a plugin"), Enabled: Flag(p, "enabled", "a plugin") ?? true))
            .Where(p => !string.IsNullOrWhiteSpace(p.Name))
            .Select(p => new CollectionPlugin(p.Name!, p.Enabled))
            .ToList();

    /// <summary>The folder name comes from a stranger, so it has to be one name under bundled/.</summary>
    private CollectionSource.Bundled? Bundled(string? name, string where)
    {
        var folder = name is null or "." or ".." || name.IndexOfAny(['/', '\\', '\0']) >= 0
            ? null
            : Named(_bundledFolders ??= Folders(Child(new DirectoryInfo(_folder), BundledFolder)), name);
        if (folder == null)
        {
            _log($"The collection has no bundled folder for {where}.");
            return null;
        }

        if (!_packed.TryGetValue(folder.FullName, out var bundled))
            _packed[folder.FullName] = bundled = Pack(folder);
        return bundled;
    }

    private CollectionSource.Bundled? Pack(DirectoryInfo folder)
    {
        var files = FilesUnder(folder, "").OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        if (files.Count == 0)
        {
            _log($"The bundled folder '{folder.Name}' holds no file.");
            return null;
        }

        var package = Path.Combine(_workFolder, $"{_packed.Count}.zip");
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
            foreach (var (path, file) in files)
            {
                var entry = zip.CreateEntry(path);
                entry.LastWriteTime = ZipTime;
                using var input = file.OpenRead();
                using var output = entry.Open();
                input.CopyTo(output);
            }

        using var written = File.OpenRead(package);
        return new CollectionSource.Bundled(package)
        {
            FileName = folder.Name + ".zip",
            Size = written.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(written)),
            Result = files.Select(f => f.Path.Replace('/', '\\')).Select(p => new FileMove(p, p)).ToList(),
        };
    }

    private IEnumerable<(string Path, FileInfo File)> FilesUnder(DirectoryInfo folder, string prefix)
    {
        foreach (var each in folder.EnumerateFileSystemInfos())
        {
            var path = prefix + each.Name;
            if (IsLink(each) || each.Name.Contains('\\') || !Stays(path))
                _log($"'{path}' in the collection is not followed or copied.");
            else if (each is FileInfo file)
                yield return (path, file);
            else
                foreach (var inside in FilesUnder((DirectoryInfo)each, path + "/"))
                    yield return inside;
        }
    }

    private bool HasIniTweaks() =>
        Child(new DirectoryInfo(_folder), IniTweaksFolder) is { } folder && FilesUnder(folder, "").Any();

    private static ILookup<string, DirectoryInfo> Folders(DirectoryInfo? parent) =>
        (parent?.EnumerateDirectories() ?? []).Where(d => !IsLink(d))
            .ToLookup(d => d.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Ignoring case where no name matches exactly.</summary>
    private static DirectoryInfo? Named(ILookup<string, DirectoryInfo> folders, string name) =>
        folders[name].OrderBy(d => d.Name != name).ThenBy(d => d.Name, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>Never a link.</summary>
    private static DirectoryInfo? Child(DirectoryInfo parent, string name) => Named(Folders(parent), name);

    private static bool IsEmpty(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => true,
        JsonValueKind.String => value.GetString()!.Length == 0,
        JsonValueKind.Array => value.GetArrayLength() == 0,
        JsonValueKind.Object => !value.EnumerateObject().Any(),
        _ => false,
    };

    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget != null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private void Note(ExtraKind kind, int? mod = null)
    {
        if (!_extras.TryGetValue(kind, out var mods)) _extras[kind] = mods = [];
        if (mod is { } position) mods.Add(position);
    }

    private JsonElement? Field(JsonElement of, string name, JsonValueKind kind, string where)
    {
        if (of.ValueKind != JsonValueKind.Object || !of.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind == kind) return value;

        Ignored(name, where);
        return null;
    }

    private void Ignored(string name, string where) =>
        _log($"'{name}' of {where} is not of the expected type, so it is ignored.");

    private string? Text(JsonElement of, string name, string where) =>
        Field(of, name, JsonValueKind.String, where)?.GetString();

    private long? Number(JsonElement of, string name, string where)
    {
        if (Field(of, name, JsonValueKind.Number, where) is not { } value) return null;
        if (value.TryGetInt64(out var number)) return number;

        Ignored(name, where);
        return null;
    }

    private bool? Flag(JsonElement of, string name, string where)
    {
        if (of.ValueKind != JsonValueKind.Object || !of.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();

        Ignored(name, where);
        return null;
    }

    private List<JsonElement> Objects(JsonElement of, string name, string where)
    {
        if (Field(of, name, JsonValueKind.Array, where) is not { } list) return [];

        var objects = list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToList();
        if (objects.Count < list.GetArrayLength()) Ignored(name, where);
        return objects;
    }

    /// <summary>Whether a list or an object of that name holds anything.</summary>
    private bool HasAny(JsonElement of, string name)
    {
        if (of.ValueKind != JsonValueKind.Object || !of.TryGetProperty(name, out var value)) return false;

        return value.ValueKind switch
        {
            JsonValueKind.Array => value.GetArrayLength() > 0,
            JsonValueKind.Object => value.EnumerateObject().Any(),
            _ => false,
        };
    }
}
