using System;
using System.IO;
using System.Linq;

namespace CatModManager.PluginSdk;

/// <summary>
/// File and folder names every filesystem CMM meets will take. <see cref="Path.GetInvalidFileNameChars"/>
/// answers for the running OS only, and on Linux it allows <c>: * ? " &lt; &gt; |</c>, which an
/// NTFS or exFAT game library rejects with "Invalid argument".
/// </summary>
public static class PortableFileName
{
    private static readonly char[] Rejected =
        ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>True when Windows, NTFS or exFAT would refuse <paramref name="c"/> in a name.</summary>
    public static bool IsRejected(char c) => c < 32 || Rejected.Contains(c);

    /// <summary>
    /// <paramref name="name"/> with every rejected character replaced, and without the trailing dots
    /// and spaces Windows drops silently. May come back empty.
    /// </summary>
    public static string Clean(string name, char replacement = '_')
    {
        var cleaned = new string(name.Select(c => IsRejected(c) ? replacement : c).ToArray());
        return cleaned.TrimEnd('.', ' ');
    }
}
