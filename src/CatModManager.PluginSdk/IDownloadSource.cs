using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <param name="Reference">Names the file inside its source, as in <see cref="DownloadRequest"/>.</param>
/// <param name="FileName">What the source calls the file.</param>
public sealed record RecognisedFile(string Reference, string FileName);

/// <summary>One place CMM can download from, taught by a plugin.</summary>
[ImplementedBy(ImplementedBy.Plugins)]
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
    /// Whether a list that names only this domain, as <see cref="ManagedGame.NexusDomain"/> does, is for that game, or null when it
    /// cannot tell.
    /// </summary>
    bool? IsListFor(string domain, ManagedGame game) => null;

    /// <summary>Called off the UI thread. Cancelled when the item is.</summary>
    Task<DownloadAnswer> ResolveAsync(DownloadRequest request, CancellationToken cancellation);

    /// <summary>The folder of the mod this file updates, or null when it makes a new one.</summary>
    string? InstalledFolder(string reference);

    /// <summary>
    /// The files of that game whose content has this MD5, or none. Nothing but the hash, and what names
    /// the game, may be sent. Called off the UI thread.
    /// </summary>
    /// <param name="md5">In hexadecimal.</param>
    /// <exception cref="System.Exception">
    /// The source could not be asked. Its message is shown to the user.
    /// </exception>
    Task<IReadOnlyList<RecognisedFile>> RecogniseAsync(string md5, ManagedGame game, CancellationToken cancellation);

    /// <summary>
    /// What it shows about the account, or null. The host casts it to Avalonia.Controls.Control.
    /// </summary>
    object? CreateStatusView();
}
