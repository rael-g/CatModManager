using System;
using System.Collections.Generic;
using System.IO;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

public class PluginContext : IPluginContext
{
    public IPluginLogger    Log         { get; }
    public IEventBus        Events      { get; }
    public IPluginRegistrar Ui          { get; }
    public IModManagerState State       { get; }
    public IArchiveExtractor ArchiveExtractor { get; }
    public string           DataFolder
    {
        get
        {
            Directory.CreateDirectory(_dataFolder);
            return _dataFolder;
        }
    }
    public IReadOnlyList<string> GameDefinitionFolders { get; }
    public IPluginSettings  Settings    { get; }
    public IDownloads       Downloads   { get; }
    public IRecipeExport    RecipeExport { get; }
    public IModOrigins      Origins     { get; }
    public IPluginProfileData ProfileData { get; }

    private readonly string _dataFolder;

    public PluginContext(
        string           pluginId,
        IPluginLogger    log, 
        IEventBus        events, 
        IPluginRegistrar ui, 
        IModManagerState state, 
        IArchiveExtractor extractor,
        ICatPathService  pathService,
        IPluginSettings  settings,
        IDownloads       downloads,
        IModOrigins      origins,
        IPluginProfileData profileData,
        IRecipeExport    recipeExport)
    {
        Log              = log;
        Events           = events;
        Ui               = ui;
        State            = state;
        ArchiveExtractor = extractor;
        _dataFolder      = Path.Combine(pathService.BaseDataPath, "plugins", pluginId);
        GameDefinitionFolders =
            [Path.Combine(AppContext.BaseDirectory, "game_definitions"), pathService.GameSupportsPath];
        Settings         = settings;
        Downloads        = downloads;
        Origins          = origins;
        ProfileData      = profileData;
        RecipeExport     = recipeExport;
    }
}
