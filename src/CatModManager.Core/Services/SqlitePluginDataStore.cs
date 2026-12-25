using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

public sealed class SqlitePluginDataStore(AppDatabase database, ILogService log) : IPluginDataStore
{
    private readonly List<OfPlugin> _handedOut = [];

    public IPluginProfileData For(string pluginId)
    {
        var data = new OfPlugin(database, pluginId);
        _handedOut.Add(data);
        return data;
    }

    public void Store(long profileId, string pluginId, string key, string json) =>
        Write(database, profileId, pluginId, key, json);

    private static void Write(AppDatabase database, long profileId, string pluginId, string key, string json)
    {
        using var conn = database.Open();
        Db.Execute(conn, null, """
            INSERT INTO plugin_profile_data (profile_id, plugin_id, key, value)
            SELECT id, @plugin, @key, @value FROM profiles WHERE id = @p
            ON CONFLICT (profile_id, plugin_id, key) DO UPDATE SET value = excluded.value
            """,
            ("@p", profileId), ("@plugin", pluginId), ("@key", key), ("@value", json));
    }

    public void Drop(string pluginId) => _handedOut.RemoveAll(d => IsSame(d.PluginId, pluginId));

    private static bool IsSame(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    public void Gather(long profileId)
    {
        foreach (var data in _handedOut) data.Gather(profileId, log);
    }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> AllOf(long profileId)
    {
        Gather(profileId);

        using var conn = database.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = "SELECT plugin_id, key, value FROM plugin_profile_data WHERE profile_id = @p";
        cmd.Parameters.AddWithValue("@p", profileId);

        var all = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (!all.TryGetValue(reader.GetString(0), out var values))
                all[reader.GetString(0)] = values = new Dictionary<string, string>();
            ((Dictionary<string, string>)values)[reader.GetString(1)] = reader.GetString(2);
        }
        return all;
    }

    public RecipePluginData ForRecipe(long profileId, IReadOnlyList<EnabledMod> enabled)
    {
        var kept = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var failed = new List<string>();
        var notLoaded = new List<string>();
        foreach (var (plugin, values) in AllOf(profileId))
        {
            if (!_handedOut.Any(d => IsSame(d.PluginId, plugin)))
            {
                notLoaded.Add(plugin);
                continue;
            }

            var filter = _handedOut.LastOrDefault(d => IsSame(d.PluginId, plugin) && d.Filter != null)?.Filter;
            var written = new Dictionary<string, string>();
            foreach (var (key, value) in values)
            {
                try
                {
                    if ((filter == null ? value : filter(key, value, enabled)) is { } trimmed)
                        written[key] = trimmed;
                }
                catch (Exception ex)
                {
                    log.LogError($"Plugin '{plugin}' could not trim '{key}' for a recipe, which leaves it out", ex);
                    if (!failed.Contains(plugin)) failed.Add(plugin);
                }
            }
            if (written.Count > 0) kept[plugin] = written;
        }
        return new RecipePluginData(kept, failed, notLoaded);
    }

    private sealed class OfPlugin(AppDatabase database, string pluginId) : IPluginProfileData
    {
        public event Action<long>? Gathering;

        public string PluginId => pluginId;

        public RecipeValueFilter? Filter { get; private set; }

        public void ForRecipes(RecipeValueFilter filter) => Filter = filter;

        public void Gather(long profileId, ILogService log)
        {
            foreach (var handler in Delegate.EnumerateInvocationList(Gathering))
            {
                try { handler(profileId); }
                catch (Exception ex)
                {
                    log.LogError($"Plugin '{pluginId}' could not bring its profile data up to date", ex);
                }
            }
        }

        public T Get<T>(long profileId, string key) where T : class, new()
        {
            using var conn = database.Open();
            using var cmd  = conn.CreateCommand();
            cmd.CommandText = """
                SELECT value FROM plugin_profile_data
                WHERE profile_id = @p AND plugin_id = @plugin AND key = @key
                """;
            cmd.Parameters.AddWithValue("@p", profileId);
            cmd.Parameters.AddWithValue("@plugin", pluginId);
            cmd.Parameters.AddWithValue("@key", key);

            if (cmd.ExecuteScalar() is not string json) return new T();
            try { return JsonSerializer.Deserialize<T>(json) ?? new T(); }
            catch (JsonException) { return new T(); }
        }

        public void Set<T>(long profileId, string key, T value) where T : class =>
            Write(database, profileId, pluginId, key, JsonSerializer.Serialize(value));
    }
}
