namespace CatModManager.PluginSdk;

/// <summary>
/// One mod an installer produces from an archive. A null <paramref name="Name"/> takes the name the
/// core suggests for the archive; a null <paramref name="MountPointId"/> takes the game's default;
/// <paramref name="Choices"/> are this part's own, when they differ from the result's.
/// </summary>
public sealed record InstalledPart(string? Name, FileMapping FileMapping, string? MountPointId = null,
    string? Choices = null);

public class InstallResult
{
    public bool IsSuccess { get; init; }
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// The mods the archive becomes, each its own row. Parts install independently: one failing
    /// does not undo another.
    /// </summary>
    public IReadOnlyList<InstalledPart> Parts { get; init; } = [];

    /// <summary>What was chosen, in the installer's own format, or null when nothing was.</summary>
    public string? Choices { get; init; }

    /// <summary>Nothing was installed because the user has to be asked and may not be.</summary>
    public bool MustAsk { get; init; }

    /// <summary>One mod, named and mounted by the core's defaults.</summary>
    public static InstallResult Success(FileMapping fileMapping, string? choices = null) =>
        Success([new InstalledPart(null, fileMapping)], choices);

    /// <exception cref="ArgumentException"><paramref name="parts"/> is empty.</exception>
    public static InstallResult Success(IReadOnlyList<InstalledPart> parts, string? choices = null) =>
        parts.Count == 0
            ? throw new ArgumentException("An install produces at least one part.", nameof(parts))
            : new() { IsSuccess = true, Parts = parts, Choices = choices };

    /// <summary>The user backed out. Nothing installs and nothing is reported as failed.</summary>
    public static InstallResult Cancelled() => new() { IsSuccess = false };

    public static InstallResult HasToAsk() => new() { IsSuccess = false, MustAsk = true };

    public static InstallResult Failure(string error) =>
        new() { IsSuccess = false, ErrorMessage = error };
}
