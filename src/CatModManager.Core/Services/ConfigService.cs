using CatModManager.Core.Models;
using Microsoft.Data.Sqlite;

namespace CatModManager.Core.Services;

public class ConfigService : IConfigService
{
    private readonly AppDatabase _db;
    private readonly ILogService _log;
    private AppConfig _current = new();

    public AppConfig Current => _current;

    public ConfigService(AppDatabase db, ILogService log)
    {
        _db  = db;
        _log = log;
        Load();
    }

    public void Load()
    {
        try
        {
            using var conn = _db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM app_config";
            using var reader = cmd.ExecuteReader();
            var config = new AppConfig();
            while (reader.Read())
            {
                switch (reader.GetString(0))
                {
                    case "LastProfileName": config.LastProfileName = reader.GetString(1); break;
                    case "LastGameId":      config.LastGameId      = ReadLong(reader); break;
                    case "LastProfileId":   config.LastProfileId   = ReadLong(reader); break;
                    case "Theme":           config.Theme           = reader.GetString(1); break;
                    case "ModSortColumn":    config.ModSortColumn    = reader.GetString(1); break;
                    case "ModSortAscending": config.ModSortAscending = ReadBool(reader, config.ModSortAscending); break;
                }
            }
            _current = config;
        }
        catch (Exception ex)
        {
            _current = new AppConfig();
            _log.LogError(
                "[Config] Could not read the settings. Theme, last profile and sort order are back " +
                "to their defaults for this session, and saving will overwrite what is stored.", ex);
        }
    }

    /// <summary>
    /// The value stored under this key, or zero. Values are held as text, so a key written by an
    /// older version — or by hand — is a reason to fall back, not to fail to start.
    /// </summary>
    private static long ReadLong(Microsoft.Data.Sqlite.SqliteDataReader reader)
        => long.TryParse(reader.GetString(1), out var value) ? value : 0;

    /// <summary>
    /// The flag stored under this key, or <paramref name="fallback"/> when it is not one of the two
    /// values this writes. Same reasoning as <see cref="ReadLong"/>: a bad value is not a reason to
    /// fail to start.
    /// </summary>
    private static bool ReadBool(SqliteDataReader reader, bool fallback)
        => reader.GetString(1) switch { "1" => true, "0" => false, _ => fallback };

    public void Save()
    {
        try
        {
            using var conn = _db.Open();

            void Upsert(string key, string value)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO app_config (key, value) VALUES (@key, @value) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("@key",   key);
                cmd.Parameters.AddWithValue("@value", value);
                cmd.ExecuteNonQuery();
            }

            Upsert("LastProfileName", _current.LastProfileName ?? string.Empty);
            Upsert("LastGameId",      _current.LastGameId.ToString());
            Upsert("LastProfileId",   _current.LastProfileId.ToString());
            Upsert("Theme",           _current.Theme           ?? "Dark");
            Upsert("ModSortColumn",    _current.ModSortColumn   ?? "Priority");
            Upsert("ModSortAscending", _current.ModSortAscending ? "1" : "0");
        }
        catch (Exception ex) { _log.LogError("[Config] Could not save the settings", ex); }
    }
}
