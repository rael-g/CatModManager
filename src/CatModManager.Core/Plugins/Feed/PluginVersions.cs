using System;
using System.Collections.Generic;
using System.Linq;

namespace CatModManager.Core.Plugins.Feed;

/// <summary>The order of package versions, which is that of semantic versioning with four numbers.</summary>
public sealed class PluginVersions : IComparer<string>
{
    public static readonly PluginVersions Order = new();

    public static bool IsPrerelease(string version) => version.Contains('-');

    public int Compare(string? x, string? y)
    {
        var (one, oneLabel) = Split(x!);
        var (other, otherLabel) = Split(y!);
        if (one.CompareTo(other) is not 0 and var numbers) return numbers;
        if (oneLabel == null || otherLabel == null) return (oneLabel == null).CompareTo(otherLabel == null);

        var first = oneLabel.Split('.');
        var second = otherLabel.Split('.');
        foreach (var (a, b) in first.Zip(second))
        {
            var isNumber = long.TryParse(a, out var m);
            var isOtherNumber = long.TryParse(b, out var n);
            var compared = isNumber && isOtherNumber ? m.CompareTo(n)
                : isNumber != isOtherNumber ? (isNumber ? -1 : 1)
                : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            if (compared != 0) return compared;
        }
        return first.Length.CompareTo(second.Length);
    }

    private static (Version Numbers, string? Label) Split(string version)
    {
        var parts = version.Split('+')[0].Split('-', 2);
        var numbers = parts[0].Split('.').Select(int.Parse).Concat([0, 0, 0]).Take(4).ToArray();
        return (new Version(numbers[0], numbers[1], numbers[2], numbers[3]), parts.Length == 2 ? parts[1] : null);
    }
}
