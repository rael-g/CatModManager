namespace CatModManager.PluginSdk;

/// <summary>
/// Renames files on their way into the game folder, after conflicts are settled.
///
/// The file keeps its own name in the mod folder, so the new name is not stored anywhere and is
/// derived again on every mount. Runs once per deployed file, before anything is written.
/// </summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IDeployPathRewriter
{
    /// <param name="destination">
    /// The path as it would be deployed, relative to the game folder — or, for a mount point that
    /// does not live below the game folder, relative to that mount point and prefixed with its id
    /// and a colon: <c>override:packages\core\foo.dazip</c>. A colon cannot appear in a path
    /// segment, so the two forms never look alike.
    /// </param>
    /// <param name="owner">The mod that won this path.</param>
    /// <returns>
    /// The path to deploy to instead, spelled the way <paramref name="destination"/> was, or null
    /// to leave it alone. One that the mount point carrying the file cannot reach is refused and
    /// logged.
    /// </returns>
    string? Rewrite(string destination, IModInfo owner);
}
