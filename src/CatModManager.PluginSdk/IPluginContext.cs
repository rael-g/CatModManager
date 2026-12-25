using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>Context injected into every plugin during initialization.</summary>
[ImplementedBy(ImplementedBy.Cmm)]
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
    /// <summary>
    /// The folder this plugin keeps its data in, its own and nobody else's. It is created when first
    /// asked for.
    /// </summary>
    string           DataFolder  { get; }
    /// <summary>
    /// The folders CMM reads game definitions (<c>*.toml</c>) from. A definition in a later folder
    /// replaces one with the same <c>GameId</c> in an earlier one. A folder may not exist.
    /// </summary>
    IReadOnlyList<string> GameDefinitionFolders { get; }
}

