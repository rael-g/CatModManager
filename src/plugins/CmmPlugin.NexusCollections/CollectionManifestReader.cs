using System.Text.Json;
using System.Text.Json.Serialization;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusCollections;

/// <summary>Reads collection.json.</summary>
public static class CollectionManifestReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <exception cref="JsonException">The text is not a manifest.</exception>
    public static CollectionManifest Read(string json)
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(json, Json) ?? throw new JsonException("It is empty.");

        return new CollectionManifest
        {
            Domain = manifest.Info?.DomainName ?? "",
            Mods = (manifest.Mods ?? []).OfType<Entry>().Select(Mod).ToList(),
            Unread = manifest.Unread?.Keys.ToList() ?? [],
        };
    }

    private static CollectionMod Mod(Entry entry)
    {
        var name = entry.Name ?? "";
        CollectionSource source = string.Equals(entry.Source?.Type, "nexus", StringComparison.OrdinalIgnoreCase)
            ? new CollectionSource.NexusFile(entry.Source!.GameDomain ?? "", entry.Source.ModId, entry.Source.FileId)
            {
                Size = entry.Source.FileSize,
            }
            : new CollectionSource.Elsewhere(null, "The collection does not say where to get this mod.");

        return new CollectionMod(name, entry.Version ?? "", source)
        {
            Optional = entry.Optional,
            Choices = Choices(entry.Choices),
        };
    }

    private static FomodPreset? Choices(Fomod? choices) =>
        string.Equals(choices?.Type, "fomod", StringComparison.OrdinalIgnoreCase)
            ? new FomodPreset
            {
                Steps = (choices!.Options ?? []).Select(step => new FomodPresetStep
                {
                    Name = step.Name ?? "",
                    Groups = (step.Groups ?? []).Select(group => new FomodPresetGroup
                    {
                        Name = group.Name ?? "",
                        Options = (group.Choices ?? [])
                            .Select(c => new FomodPresetOption(c.Idx, c.Name ?? "")).ToList(),
                    }).ToList(),
                }).ToList(),
            }
            : null;

    private sealed class Manifest
    {
        public Info? Info { get; set; }
        public List<Entry?>? Mods { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unread { get; set; }
    }

    private sealed record Info(string? DomainName);

    private sealed record Entry(string? Name, string? Version, bool Optional, Source? Source, Fomod? Choices);

    private sealed record Source(string? Type, int ModId, long FileId, string? GameDomain, long? FileSize);

    private sealed record Fomod(string? Type, List<Step>? Options);

    private sealed record Step(string? Name, List<Group>? Groups);

    private sealed record Group(string? Name, List<Choice>? Choices);

    private sealed record Choice(string? Name, int Idx);
}
