using System.Text;

namespace CatModManager.PluginSdk;

/// <summary>A file a source is asked for.</summary>
/// <param name="Source">The <see cref="IDownloadSource.Id"/> that knows the file.</param>
/// <param name="Reference">Names the file inside the source. Never carries the grant.</param>
public sealed record DownloadRequest(string Source, string Reference)
{
    public string?      Name        { get; init; }
    public string?      Version     { get; init; }
    public string?      Group       { get; init; }
    public InstallerChoices? Choices { get; init; }

    /// <summary>A one-time permission to download. CMM never writes it to disk or to the log.</summary>
    public string? Grant { get; init; }

    private bool PrintMembers(StringBuilder text)
    {
        text.Append($"Source = {Source}, Reference = {Reference}, Name = {Name}, Version = {Version}");
        return true;
    }
}
