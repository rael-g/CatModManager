namespace CatModManager.PluginSdk;

/// <summary>What was chosen in an installer. Only the installer of that name reads the text.</summary>
/// <param name="Installer">The <see cref="IModInstaller.Name"/>.</param>
public sealed record InstallerChoices(string Installer, string Data);
