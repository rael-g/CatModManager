using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>What a source says about a request.</summary>
public abstract record DownloadAnswer
{
    private DownloadAnswer() { }

    /// <summary>The file can be transferred now.</summary>
    /// <param name="Url">http or https.</param>
    /// <param name="FileName">CMM reduces it to a name the disk accepts.</param>
    public sealed record Ready(string Url, string FileName) : DownloadAnswer
    {
        public string? Name    { get; init; }
        public string? Version { get; init; }
        public string? Group   { get; init; }
    }

    /// <summary>The user has to click on a page, which sends a link back.</summary>
    public sealed record NeedsUser(string Page) : DownloadAnswer;

    /// <summary>The request stands for these, in this order.</summary>
    public sealed record Expands(IReadOnlyList<DownloadRequest> Requests) : DownloadAnswer;

    /// <param name="Message">Shown to the user.</param>
    public sealed record Refused(string Message) : DownloadAnswer;
}
