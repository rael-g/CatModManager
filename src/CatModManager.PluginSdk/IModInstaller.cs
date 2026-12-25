using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>Intercepts mod installation for a specific archive format (FOMOD, BAIN, etc.).</summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IModInstaller
{
    /// <summary>Stored with the choices it makes, so it must not change between versions.</summary>
    string Name { get; }

    /// <summary>Returns true if this installer can handle the given archive.</summary>
    bool CanInstall(string archivePath);

    /// <summary>
    /// Whether it heeds <see cref="IInstallContext.MayAsk"/>. CMM only runs an installer while it may
    /// not ask when this is true.
    /// </summary>
    bool HeedsMayAsk => false;

    Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx);
}

