using System.Collections.Generic;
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
public interface IPostInstallStage
{
    /// <summary>
    /// Returns the mapping to install: archive-relative source path to mod-root-relative
    /// destination, with "" meaning the mod root. Returning the input unchanged is the no-op.
    /// </summary>
    Task<Dictionary<string, string>> TransformAsync(
        string archivePath,
        IReadOnlyDictionary<string, string> fileMapping,
        IInstallContext ctx);
}
