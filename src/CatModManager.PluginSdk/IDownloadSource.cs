using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>One place CMM can download from, taught by a plugin.</summary>
public interface IDownloadSource
{
    /// <summary>Stored with every item of this source, so it must not change between versions.</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>The link schemes it reads, without <c>://</c>.</summary>
    IReadOnlyList<string> LinkSchemes { get; }

    /// <summary>The request the link stands for, or null when it is not one of this source's.</summary>
    DownloadRequest? Read(string link);

    /// <summary>Whether the file is for that game, or null when it cannot tell.</summary>
    bool? IsFor(string reference, ManagedGame game);

    /// <summary>
    /// Whether a list that names only this Nexus Mods style domain is for that game, or null when it
    /// cannot tell.
    /// </summary>
    bool? IsListFor(string domain, ManagedGame game) => null;

    /// <summary>Called off the UI thread. Cancelled when the item is.</summary>
    Task<DownloadAnswer> ResolveAsync(DownloadRequest request, CancellationToken cancellation);

    /// <summary>The folder of the mod this file updates, or null when it makes a new one.</summary>
    string? InstalledFolder(string reference);

    /// <summary>
    /// What it shows about the account, or null. The host casts it to Avalonia.Controls.Control.
    /// </summary>
    object? CreateStatusView();
}
