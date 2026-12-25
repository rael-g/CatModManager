namespace CatModManager.PluginSdk;

[ImplementedBy(ImplementedBy.Cmm)]
public interface IInstallContext
{
    string        DestinationFolder { get; }
    IPluginLogger Log              { get; }

    /// <summary>
    /// Choices made ahead of time for this installer, in its own format, or null. The installer
    /// applies them and asks only for what they do not settle.
    /// </summary>
    string?       Choices          { get; }

    /// <summary>
    /// Whether the installer may open anything for the user. When it may not and something is left
    /// to ask, it answers <see cref="InstallResult.HasToAsk"/>.
    /// </summary>
    bool          MayAsk           => true;
}

