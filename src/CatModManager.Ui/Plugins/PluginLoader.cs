using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Ui.Services;

namespace CatModManager.Ui.Plugins;

public sealed record LoadedPlugin(PluginAssemblyMetadata Metadata, ICmmPlugin Instance);

/// <summary>
/// Scans the plugins directory, loads each plugin in an isolated AssemblyLoadContext,
/// and calls Initialize() on every discovered ICmmPlugin.
/// </summary>
public class PluginLoader
{
    private readonly ILogService        _log;
    private readonly IPluginLogger      _pluginLogger;
    private readonly IEventBus          _events;
    private readonly IPluginRegistrar   _ui;
    private readonly IModManagerState   _state;
    private readonly IArchiveExtractor  _extractor;
    private readonly ICatPathService    _pathService;
    private readonly SettingsStores     _settings;
    private readonly IDownloads         _downloads;
    private readonly IModOrigins        _origins;
    private readonly IPluginDataStore   _profileData;
    private readonly IRecipeExport      _recipeExport;

    private readonly List<LoadedPlugin> _loaded = new();

    public IReadOnlyList<LoadedPlugin> LoadedPlugins => _loaded;

    public PluginLoader(
        ILogService        log,
        IPluginLogger      pluginLogger,
        IEventBus          events,
        IPluginRegistrar   ui,
        IModManagerState   state,
        IArchiveExtractor  extractor,
        ICatPathService    pathService,
        SettingsStores     settings,
        IDownloads         downloads,
        IModOrigins        origins,
        IPluginDataStore   profileData,
        IRecipeExport      recipeExport)
    {
        _log             = log;
        _pluginLogger    = pluginLogger;
        _events          = events;
        _ui              = ui;
        _state           = state;
        _extractor       = extractor;
        _pathService     = pathService;
        _settings        = settings;
        _downloads       = downloads;
        _origins         = origins;
        _profileData     = profileData;
        _recipeExport    = recipeExport;
    }

    public void LoadFrom(string pluginsDirectory)
    {
        if (!Directory.Exists(pluginsDirectory)) return;

        foreach (var dir in Directory.GetDirectories(pluginsDirectory))
        {
            var dlls = Directory.GetFiles(dir, "CmmPlugin.*.dll");
            foreach (var dll in dlls)
                TryLoadPlugin(dll);
        }
    }

    public virtual async Task ShutdownAllAsync()
    {
        foreach (var (metadata, plugin) in _loaded)
        {
            try { await plugin.ShutdownAsync(); }
            catch (Exception ex) { _log.LogError($"Plugin shutdown error: {metadata.Name}", ex); }
        }
        _loaded.Clear();
    }

    /// <summary>Initializes a plugin and counts it as loaded.</summary>
    /// <exception cref="Exception">Whatever its <see cref="ICmmPlugin.Initialize"/> throws.</exception>
    internal void Start(PluginAssemblyMetadata metadata, ICmmPlugin plugin)
    {
        var registrar = new StartingPluginRegistrar(_ui);
        var context = new PluginContext(
            metadata.Id, _pluginLogger, _events, registrar, _state, _extractor, _pathService,
            _settings.For(metadata.Id), _downloads, _origins, _profileData.For(metadata.Id), _recipeExport);

        try
        {
            plugin.Initialize(context);
        }
        catch
        {
            registrar.Failed();
            _profileData.Drop(metadata.Id);
            throw;
        }

        var host = _ui as UiExtensionHost;
        if (host != null) host.AttributingTo = metadata.Id;
        try { registrar.Started(); }
        finally
        {
            if (host != null) host.AttributingTo = null;
        }

        _loaded.Add(new LoadedPlugin(metadata, plugin));
        _log.Log($"Plugin loaded: {metadata.Name} v{metadata.Version} by {metadata.Author}");
    }

    private void TryLoadPlugin(string dllPath)
    {
        try
        {
            var metadata = PluginAssemblyMetadata.Read(dllPath);
            var alc      = new AssemblyLoadContext(Path.GetFileNameWithoutExtension(dllPath), isCollectible: false);
            var assembly = alc.LoadFromAssemblyPath(dllPath);

            var pluginTypes = assembly.GetExportedTypes()
                .Where(t => typeof(ICmmPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);

            foreach (var type in pluginTypes)
            {
                if (Activator.CreateInstance(type) is ICmmPlugin plugin) Start(metadata, plugin);
            }
        }
        catch (Exception ex)
        {
            _log.LogError($"Failed to load plugin from {Path.GetFileName(dllPath)}", ex);
        }
    }
}
