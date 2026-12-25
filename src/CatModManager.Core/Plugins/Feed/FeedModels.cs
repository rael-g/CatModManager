using System.Collections.Generic;

namespace CatModManager.Core.Plugins.Feed;

/// <summary>A plugin as the search of nuget.org describes it.</summary>
/// <param name="Version">The newest one the search knows of.</param>
/// <param name="Authors">What the package claims.</param>
/// <param name="Owners">The accounts of nuget.org that publish it.</param>
public sealed record FeedPlugin(
    string Id, string Version, string Description, IReadOnlyList<string> Authors, IReadOnlyList<string> Owners,
    long Downloads, string Title = "")
{
    /// <summary>What it is called, which is a claim of its own: show the id with it.</summary>
    public string Name => Title.Length > 0 ? Title : Id;
}

/// <param name="Total">How many the search found, of which these are some.</param>
public sealed record FeedPage(IReadOnlyList<FeedPlugin> Plugins, int Total);

/// <summary>One published version of a plugin.</summary>
/// <param name="Version">As folders and records spell it.</param>
/// <param name="SdkRange">The versions of the SDK it says it works with, or empty.</param>
/// <param name="Deprecation">What its owner says of it being deprecated, or null when it is not.</param>
/// <param name="Vulnerabilities">The advisories known against it.</param>
/// <param name="Package">Where the package is.</param>
/// <param name="Details">Where its published hash is.</param>
public sealed record FeedVersion(
    string Id, string Version, string SdkRange, bool Listed, string? Deprecation,
    IReadOnlyList<string> Vulnerabilities, string Package, string Details);

/// <param name="Total">Null when the server did not say.</param>
public sealed record FeedProgress(long Received, long? Total);
