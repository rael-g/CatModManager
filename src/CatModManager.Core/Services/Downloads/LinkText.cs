using System.Text.RegularExpressions;

namespace CatModManager.Core.Services.Downloads;

/// <summary>Links as the application sees them: a scheme, and the rest is the source's business.</summary>
public static partial class LinkText
{
    [GeneratedRegex("^([a-z][a-z0-9+.-]+)://", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    public static bool IsLink(string text) => Scheme().IsMatch(text);

    /// <summary>What may be written to a log: a link carries the grant.</summary>
    public static string Redacted(string link) =>
        Scheme().Match(link) is { Success: true } match ? match.Value + "..." : "...";
}
