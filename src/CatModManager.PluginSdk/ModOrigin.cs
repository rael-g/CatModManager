namespace CatModManager.PluginSdk;

/// <summary>Where the package of a mod was downloaded from.</summary>
/// <param name="Source">The <see cref="IDownloadSource.Id"/> that knows the file.</param>
/// <param name="Reference">Names the file inside the source.</param>
public sealed record ModOrigin(string Source, string Reference);
