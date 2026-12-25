using System;
using System.Collections.Generic;
using System.Linq;

namespace CatModManager.Core.Plugins.Feed;

/// <summary>Which of the published versions of a plugin is the one for this CMM.</summary>
/// <param name="Best">The newest that works here, or null when none does.</param>
/// <param name="Newer">A newer one that does not work here, or null.</param>
/// <param name="Why">Why none works, or null.</param>
public sealed record VersionChoice(FeedVersion? Best, string? Newer, string? Why)
{
    /// <summary>
    /// Versions not listed are left out, and prereleases are only chosen when no stable one works or
    /// when a prerelease is installed.
    /// </summary>
    public static VersionChoice Of(IEnumerable<FeedVersion> versions, HostVersions host, string? installed)
    {
        var listed = versions.Where(v => v.Listed).OrderByDescending(v => v.Version, PluginVersions.Order).ToList();
        if (listed.Count == 0) return new VersionChoice(null, null, "No version is published");

        var prereleases = installed != null && PluginVersions.IsPrerelease(installed);
        var working = listed.Where(v => Problem(v.SdkRange, host) == null).ToList();
        var best = prereleases
            ? working.FirstOrDefault()
            : working.FirstOrDefault(v => !PluginVersions.IsPrerelease(v.Version)) ?? working.FirstOrDefault();

        if (best == null) return new VersionChoice(null, null, Problem(listed[0].SdkRange, host));

        var newest = listed.First(v => prereleases || !PluginVersions.IsPrerelease(v.Version)
                                       || PluginVersions.IsPrerelease(best.Version));
        var newer = PluginVersions.Order.Compare(newest.Version, best.Version) > 0 ? newest.Version : null;
        return new VersionChoice(best, newer, null);
    }

    /// <summary>Why a plugin declaring this range of SDK versions does not load here, or null when it does.</summary>
    private static string? Problem(string range, HostVersions host)
    {
        var text = range.Trim();
        var bounds = text.Trim('[', ']', '(', ')').Split(',', StringSplitOptions.TrimEntries);
        Version? Number(string bound) =>
            Version.TryParse(bound.Split('-', '+')[0], out var v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;

        if (Number(bounds[0]) is not { } made) return "It does not say which SDK it works with";
        if (host.SdkProblem(made) is { } problem) return problem;

        if (bounds.Length < 2 || Number(bounds[1]) is not { } end) return null;
        var here = new Version(host.Sdk.Major, host.Sdk.Minor, Math.Max(host.Sdk.Build, 0));
        var within = text.EndsWith(']') ? here <= end : here < end;
        return within ? null : $"Made for an SDK before {end.ToString(2)}, this CMM has {here.ToString(2)}";
    }
}
