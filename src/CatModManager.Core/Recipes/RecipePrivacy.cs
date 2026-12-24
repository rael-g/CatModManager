using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CatModManager.Core.Recipes;

/// <summary>Keeps the paths and the user name of one machine out of what leaves it.</summary>
internal sealed partial class RecipePrivacy
{
    private const string Nameless = "user";

    private readonly IReadOnlyList<string> _folders;
    private readonly Regex? _userName;

    public RecipePrivacy(string userName, IEnumerable<string> folders)
    {
        _folders = folders.Select(f => f.Replace('\\', '/').TrimEnd('/'))
            .Where(f => f.Contains('/'))
            .OrderByDescending(f => f.Length)
            .ToList();
        if (userName.Length > 0)
            _userName = new Regex($@"(?<![\p{{L}}\p{{Nd}}]){Regex.Escape(userName)}(?![\p{{L}}\p{{Nd}}])",
                                  RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// For text a person reads: a path keeps only its last part, and the user name is replaced.
    /// </summary>
    public string Clean(string? text)
    {
        var clean = text ?? "";
        if (HasPath(clean))
        {
            clean = clean.Replace('\\', '/');
            foreach (var folder in _folders)
                clean = clean.Replace(folder, "/home/x", StringComparison.OrdinalIgnoreCase);
            clean = AbsolutePath().Replace(clean, m => m.Value.TrimEnd('/').Split('/')[^1]);
        }
        return _userName?.Replace(clean, Nameless) ?? clean;
    }

    /// <summary>For data a machine reads, which cannot be rewritten: whether it has to stay behind.</summary>
    public bool IsPrivate(string? text) =>
        text != null && (HasPath(text) || (_userName?.IsMatch(text) ?? false));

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

    private bool HasPath(string text)
    {
        var portable = text.Replace('\\', '/');
        return AbsolutePath().IsMatch(portable)
               || _folders.Any(f => portable.Contains(f, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex("""(?<![\p{L}\p{Nd}.])(?:[A-Za-z]:/|//(?=[^/\s]+/)|/(?=(?:home|Users|mnt|media|run|var|opt|srv|tmp)/))(?<![A-Za-z]://)[^\s"'<>|]*""")]
    private static partial Regex AbsolutePath();
}
