using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CatModManager.Core.Recipes;

/// <summary>Keeps the absolute paths and the folders of one machine out of what leaves it.</summary>
internal sealed partial class RecipePrivacy
{
    private readonly IReadOnlyList<string> _folders;

    public RecipePrivacy(IEnumerable<string> folders) =>
        _folders = folders.Select(f => f.Replace('\\', '/').TrimEnd('/'))
            .Where(f => f.Contains('/'))
            .OrderByDescending(f => f.Length)
            .ToList();

    /// <summary>
    /// For text a person reads: a path keeps only its last part, and nothing of it when it is a
    /// folder of the machine.
    /// </summary>
    public string Clean(string? text)
    {
        if (!IsPrivate(text)) return text ?? "";

        var clean = text!.Replace('\\', '/');
        foreach (var folder in _folders)
            clean = Regex.Replace(clean,
                Regex.Escape(folder) + """(?![\p{L}\p{Nd}_-])(?<inside>/[^\s"'<>|]*)?""",
                match => LastPart(match.Groups["inside"].Value), RegexOptions.IgnoreCase);

        return AbsolutePath().Replace(clean, match => HomeFolder().IsMatch(match.Value) ? "" : LastPart(match.Value));
    }

    /// <summary>For data a machine reads, which cannot be rewritten: whether it has to stay behind.</summary>
    public bool IsPrivate(string? text)
    {
        if (text == null) return false;
        var portable = text.Replace('\\', '/');
        return AbsolutePath().IsMatch(portable)
               || _folders.Any(f => portable.Contains(f, StringComparison.OrdinalIgnoreCase));
    }

    private static string LastPart(string path) => path.TrimEnd('/').Split('/')[^1];

    /// <summary>Like <see cref="IsPrivate"/>, reading the strings of JSON as well as its source.</summary>
    public bool IsPrivateData(string data)
    {
        if (IsPrivate(data)) return true;
        try
        {
            using var json = JsonDocument.Parse(data);
            return Holds(json.RootElement);
        }
        catch (JsonException) { return false; }
    }

    private bool Holds(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => IsPrivate(element.GetString()),
        JsonValueKind.Array => element.EnumerateArray().Any(Holds),
        JsonValueKind.Object => element.EnumerateObject().Any(p => IsPrivate(p.Name) || Holds(p.Value)),
        _ => false,
    };

    [GeneratedRegex("""(?<![\p{L}\p{Nd}.])(?:[A-Za-z]:/|//(?=[^/\s]+/)|/(?=(?:home|Users|mnt|media|run|var|opt|srv|tmp)/))(?<![A-Za-z]://)[^\s"'<>|]*""")]
    private static partial Regex AbsolutePath();

    [GeneratedRegex("""^(?:[A-Za-z]:)?/(?:home|Users)/[^/]*/?$""")]
    private static partial Regex HomeFolder();
}
