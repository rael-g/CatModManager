using System;
using System.Collections.Generic;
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

        var all = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (!all.TryGetValue(reader.GetString(0), out var values))
                all[reader.GetString(0)] = values = new Dictionary<string, string>();
            ((Dictionary<string, string>)values)[reader.GetString(1)] = reader.GetString(2);
        }
        return all;
    }

    private sealed class OfPlugin(AppDatabase database, string pluginId) : IPluginProfileData
    {
        public event Action<long>? Gathering;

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

        public void Set<T>(long profileId, string key, T value) where T : class
        {
            using var conn = database.Open();
            Db.Execute(conn, null, """
                INSERT INTO plugin_profile_data (profile_id, plugin_id, key, value)
                SELECT id, @plugin, @key, @value FROM profiles WHERE id = @p
                ON CONFLICT (profile_id, plugin_id, key) DO UPDATE SET value = excluded.value
                """,
                ("@p", profileId), ("@plugin", pluginId), ("@key", key),
                ("@value", JsonSerializer.Serialize(value)));
        }
    }
}
