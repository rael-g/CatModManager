using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>One plugin's <see cref="IPluginSettings"/>, held in a single JSON file.</summary>
public sealed class PluginSettingsFile : IPluginSettings
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly string        _path;
    private readonly IFileService  _files;
    private readonly IPluginLogger _log;
    private readonly JsonObject    _values;

    public PluginSettingsFile(string path, IFileService files, IPluginLogger log)
    {
        _path   = path;
        _files  = files;
        _log    = log;
        _values = Read();
    }

    public T Get<T>(string key) where T : class, new()
    {
        if (_values[key] is not { } node) return new T();
        try
        {
            return node.Deserialize<T>() ?? new T();
        }
        catch (JsonException ex)
        {
            _log.LogError($"[Settings] '{key}' in {_path} does not read as {typeof(T).Name}; using defaults", ex);
            return new T();
        }
    }

    public void Set<T>(string key, T value) where T : class
    {
        _values[key] = JsonSerializer.SerializeToNode(value);
        try
        {
            _files.CreateDirectory(Path.GetDirectoryName(_path)!);
            _files.WriteAllText(_path, _values.ToJsonString(Indented));
        }
        catch (Exception ex)
        {
            _log.LogError($"[Settings] Could not write {_path}; the change lasts until CMM closes", ex);
        }
    }

    private JsonObject Read()
    {
        if (!_files.FileExists(_path)) return new JsonObject();
        try
        {
            return JsonNode.Parse(_files.ReadAllText(_path)) as JsonObject ?? new JsonObject();
        }
        catch (Exception ex)
        {
            _log.LogError($"[Settings] Could not read {_path}; using defaults, and the next change overwrites it", ex);
            return new JsonObject();
        }
    }
}
