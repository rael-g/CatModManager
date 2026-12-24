using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CmmPlugin.NexusMods;

/// <summary>One file the search by MD5 gave.</summary>
public sealed record NexusMd5Match(int ModId, int FileId, string FileName)
{
    /// <summary>
    /// Reads a list of <c>{ "mod": {...}, "file_details": {...} }</c>. An entry that does not say which
    /// file it is, or says it is of another game or content, is passed over.
    /// </summary>
    /// <exception cref="JsonException">The answer is no list.</exception>
    public static IReadOnlyList<NexusMd5Match> Read(JsonElement answer, string domain, string md5)
    {
        if (answer.ValueKind != JsonValueKind.Array) throw new JsonException("The answer is not a list.");

        var matches = new List<NexusMd5Match>();
        foreach (var entry in answer.EnumerateArray())
        {
            if (Part(entry, "mod") is not { } mod || Part(entry, "file_details") is not { } file) continue;
            if (Number(mod, "mod_id") is not { } modId || Number(file, "file_id") is not { } fileId) continue;
            if (Differs(Text(mod, "domain_name"), domain) || Differs(Text(file, "md5"), md5)) continue;

            matches.Add(new NexusMd5Match(modId, fileId, Text(file, "file_name") ?? ""));
        }
        return matches.Distinct().ToList();
    }

    private static bool Differs(string? said, string asked) =>
        said != null && !string.Equals(said, asked, StringComparison.OrdinalIgnoreCase);

    private static JsonElement? Part(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var part)
        && part.ValueKind == JsonValueKind.Object ? part : null;

    private static string? Text(JsonElement of, string name) =>
        of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    /// <summary>A number, or one written as text.</summary>
    private static int? Number(JsonElement of, string name)
    {
        if (!of.TryGetProperty(name, out var value)) return null;

        int number = 0;
        var read = value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out number),
            JsonValueKind.String => int.TryParse(value.GetString(), out number),
            _ => false,
        };
        return read && number > 0 ? number : null;
    }
}
