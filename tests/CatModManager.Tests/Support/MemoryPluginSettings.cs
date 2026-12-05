using System.Collections.Generic;
using System.Text.Json;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Support;

public sealed class MemoryPluginSettings : IPluginSettings
{
    public Dictionary<string, string> Stored { get; } = new();

    public T Get<T>(string key) where T : class, new()
        => Stored.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json) ?? new T() : new T();

    public void Set<T>(string key, T value) where T : class
        => Stored[key] = JsonSerializer.Serialize(value);
}
