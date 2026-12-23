namespace CatModManager.PluginSdk;

/// <summary>
/// The launch in progress. Before launch a hook may replace <see cref="ExecutablePath"/> and
/// <see cref="Arguments"/> — to start a loader, a wrapper script or a compatibility layer instead —
/// and the core starts whatever they hold once every hook has run. Hooks run in registration order
/// and each sees the previous one's changes.
/// </summary>
public class LaunchContext
{
    public required string ExecutablePath { get; set; }
    public string Arguments { get; set; } = "";
    public string? GameId { get; init; }
}
