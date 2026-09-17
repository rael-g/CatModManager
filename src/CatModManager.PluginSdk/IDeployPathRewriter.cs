namespace CatModManager.PluginSdk;

/// <summary>
/// Renames files on their way into the game folder, after conflicts are settled.
///
/// The file keeps its own name in the mod folder, so the new name is not stored anywhere and is
/// derived again on every mount. Runs once per deployed file, before anything is written.
/// </summary>
public interface IDeployPathRewriter
{
    /// <param name="destination">
    /// Path relative to the game folder, as it would be deployed. Which mount point carries it is
    /// not asked and cannot be answered here.
    /// </param>
    /// <param name="owner">The mod that won this path.</param>
    /// <returns>
    /// The path to deploy to instead, relative to the game folder, or null to leave it alone. One
    /// that the mount point carrying the file cannot reach is refused and logged.
    /// </returns>
    string? Rewrite(string destination, IModInfo owner);
}
