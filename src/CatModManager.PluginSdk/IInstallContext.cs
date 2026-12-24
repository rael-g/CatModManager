namespace CatModManager.PluginSdk;

public interface IInstallContext
{
    string        DestinationFolder { get; }
    IPluginLogger Log              { get; }

    /// <summary>
    /// Choices made ahead of time for this installer, in its own format, or null. The installer
    /// applies them and asks only for what they do not settle.
    /// </summary>
    string?       Choices          { get; }
}

