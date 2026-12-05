using CatModManager.PluginSdk;
using CatModManager.Core.Models;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Services;

/// <summary>
/// CMM's own preferences, kept in the same <see cref="IPluginSettings"/> a plugin is handed.
/// </summary>
public class ConfigService : IConfigService
{
    private const string Key = "app";

    private readonly IPluginSettings _store;
    private readonly AppDatabase     _legacy;
    private readonly ILogService     _log;
    private AppConfig _current = new();

    public AppConfig Current => _current;

    private sealed class Stored
    {
        public AppConfig? App { get; set; }
    }

    /// <param name="legacy">
    /// Where older versions kept these values. Read only while <paramref name="store"/> holds
    /// nothing, and never cleared.
    /// </param>
    public ConfigService(IPluginSettings store, AppDatabase legacy, ILogService log)
    {
        _store  = store;
        _legacy = legacy;
        _log    = log;
        Load();
    }

    public void Load()
    {
        if (_store.Get<Stored>(Key).App is { } stored)
        {
            _current = stored;
            return;
        }

        _current = ReadLegacy() ?? new AppConfig();
        Save();
    }

    public void Save() => _store.Set(Key, new Stored { App = _current });

    private AppConfig? ReadLegacy()
    {
        try
        {
            using var conn = _legacy.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM app_config";
            using var reader = cmd.ExecuteReader();
            var config = new AppConfig();
            while (reader.Read())
            {
                switch (reader.GetString(0))
                {
                    case "LastProfileName":  config.LastProfileName  = reader.GetString(1); break;
                    case "LastGameId":       config.LastGameId       = ReadLong(reader); break;
                    case "LastProfileId":    config.LastProfileId    = ReadLong(reader); break;
                    case "Theme":            config.Theme            = reader.GetString(1); break;
                    case "ModSortColumn":    config.ModSortColumn    = reader.GetString(1); break;
                    case "ModSortAscending": config.ModSortAscending = ReadBool(reader, config.ModSortAscending); break;
                }
            }
            return config;
        }
        catch (Exception ex)
        {
            _log.LogError("[Config] Could not read the settings older versions kept; starting from defaults", ex);
            return null;
        }
    }

    private static long ReadLong(SqliteDataReader reader)
        => long.TryParse(reader.GetString(1), out var value) ? value : 0;

    private static bool ReadBool(SqliteDataReader reader, bool fallback)
        => reader.GetString(1) switch { "1" => true, "0" => false, _ => fallback };
}
