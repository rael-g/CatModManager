using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Core.Plugins.Feed;

/// <summary>What nuget.org says of one plugin, seen from here.</summary>
/// <param name="Gone">nuget.org has nothing of it listed.</param>
/// <param name="Choice">The version for this CMM.</param>
/// <param name="Installed">What is published of the installed version, or null when nothing is.</param>
public sealed record PublishedPlugin(bool Gone, VersionChoice Choice, FeedVersion? Installed);

/// <summary>A version to fetch and install, and who publishes it.</summary>
public sealed record FeedInstall(FeedVersion Version, IReadOnlyList<string> Owners);

/// <summary>Plugins from nuget.org into the installed ones.</summary>
public sealed class PluginCatalog(PluginFeed feed, PluginStore store)
{
    public PluginFeed Feed => feed;

    /// <param name="installed">The version installed, or null.</param>
    /// <exception cref="PluginFeedException"/>
    public async Task<PublishedPlugin> LookUpAsync(string id, string? installed, CancellationToken cancellation)
    {
        var versions = await feed.VersionsAsync(id, cancellation) ?? [];
        return new PublishedPlugin(
            !versions.Any(v => v.Listed),
            VersionChoice.Of(versions, store.Host, installed),
            versions.FirstOrDefault(v => v.Version == installed));
    }

    /// <summary>Who nuget.org says publishes the plugin, or nobody when its search does not know it.</summary>
    /// <exception cref="PluginFeedException"/>
    public async Task<IReadOnlyList<string>> OwnersAsync(string id, CancellationToken cancellation) =>
        (await feed.FindAsync(id, cancellation))?.Owners ?? [];

    /// <summary>
    /// The version to offer in place of the installed one, or null. A plugin that does not load here takes
    /// any that works, and one that does only a newer one.
    /// </summary>
    public static FeedVersion? UpdateOf(PluginRecord record, PublishedPlugin published, bool incompatible) =>
        published.Choice.Best is { } best && record.Removal == PluginRemoval.None && best.Version != record.Version
        && (incompatible || PluginVersions.Order.Compare(best.Version, record.Version) > 0)
            ? best
            : null;

    /// <summary>Downloads, checks against the published hash, and installs.</summary>
    /// <exception cref="PluginFeedException">It could not be fetched.</exception>
    /// <exception cref="PluginInstallException">The package is refused.</exception>
    public async Task<PluginRecord> InstallAsync(
        FeedInstall install, IProgress<FeedProgress>? progress, CancellationToken cancellation)
    {
        var (version, owners) = install;
        var sha512 = await feed.PublishedHashAsync(version, cancellation);
        var package = Path.Combine(Path.GetTempPath(), $"cmm-{Guid.NewGuid():N}.nupkg");
        try
        {
            await feed.DownloadAsync(version, package, progress, cancellation);
            return await Task.Run(
                () => store.Install(package, sha512, owners, (version.Id, version.Version)), cancellation);
        }
        finally { Delete(package); }
    }

    private static void Delete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
