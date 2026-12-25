using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>
/// Rewrites the file mapping an install is about to apply, after an <see cref="IModInstaller"/> has
/// produced one and before anything is written.
///
/// Unlike an installer, which is winner-take-all, every registered stage runs, each receiving what
/// the previous returned. Installs that no installer claimed still arrive here, as an identity
/// mapping of the archive's own entries.
/// </summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IPostInstallStage
{
    /// <summary>
    /// Returns the mapping to install. Returning the input unchanged is the no-op. Its order is the
    /// copy order, so reordering it changes which of two moves sharing a destination wins.
    /// </summary>
    Task<FileMapping> TransformAsync(
        string archivePath,
        FileMapping fileMapping,
        IInstallContext ctx);
}
