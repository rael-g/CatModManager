namespace CatModManager.PluginSdk;

/// <summary>Context injected into every plugin during initialization.</summary>
public interface IPluginContext
{
    IPluginLogger    Log         { get; }
    IEventBus        Events      { get; }
    IPluginRegistrar Ui          { get; }
    IModManagerState State       { get; }
    IArchiveExtractor ArchiveExtractor { get; }
    IPluginSettings  Settings    { get; }
    IPluginProfileData ProfileData { get; }
    IDownloads       Downloads   { get; }
    IRecipeExport    RecipeExport { get; }
    IModOrigins      Origins     { get; }
    /// <summary>CMM's persistent data directory. Plugins may store data in sub-folders here.</summary>
    string           AppDataPath { get; }
}

