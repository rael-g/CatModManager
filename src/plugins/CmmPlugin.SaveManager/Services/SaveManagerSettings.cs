using System.Text.Json;
using CatModManager.PluginSdk;

namespace CmmPlugin.SaveManager.Services;

/// <summary>What the user configured for one game.</summary>
public class GameSaveSettings
{
    /// <summary>Save folder chosen by hand. Wins over detection; null means detect.</summary>
    public string? SaveFolder { get; set; }

    public bool AutoSaveEnabled { get; set; }

    public int AutoSaveMinutes { get; set; } = DefaultAutoSaveMinutes;

    /// <summary>
    /// Snapshot the whole save folder right before the game starts. Off by default: a large save
    /// folder fills the slot buffer quickly.
    /// </summary>
    public bool BackupBeforeLaunch { get; set; }

    public const int DefaultAutoSaveMinutes = 5;
    public const int MinAutoSaveMinutes     = 1;
}

/// <summary>
/// Save Manager preferences, one <see cref="GameSaveSettings"/> per game id, kept in the plugin's
/// <see cref="IPluginSettings"/>.
/// </summary>
public class SaveManagerSettings
{
    private const string Key = "games";

    private readonly IPluginSettings _store;
    private readonly Model           _model;

    public class Model
    {
        public Dictionary<string, GameSaveSettings> Games { get; set; } = new();
    }

    /// <param name="legacyFile">
    /// The file older versions wrote. Read only while <paramref name="store"/> holds nothing, and
    /// never deleted.
    /// </param>
    public SaveManagerSettings(IPluginSettings store, string legacyFile, IPluginLogger log)
    {
        _store = store;
        _model = store.Get<Model>(Key);
        if (_model.Games.Count == 0 && ReadLegacy(legacyFile, log) is { Games.Count: > 0 } legacy)
        {
            _model = legacy;
            _store.Set(Key, _model);
        }
    }

    /// <summary>Settings for a game, defaulted if it has none yet. Never null, never persisted by reading.</summary>
    public GameSaveSettings For(string? gameId)
    {
        if (string.IsNullOrEmpty(gameId)) return new GameSaveSettings();
        return _model.Games.TryGetValue(gameId, out var s) ? s : new GameSaveSettings();
    }

    public void Update(string? gameId, Action<GameSaveSettings> change)
    {
        if (string.IsNullOrEmpty(gameId)) return;

        if (!_model.Games.TryGetValue(gameId, out var s))
            _model.Games[gameId] = s = new GameSaveSettings();

        change(s);
        _store.Set(Key, _model);
    }

    private static Model? ReadLegacy(string path, IPluginLogger log)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Model>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex)
        {
            log.LogError($"[SaveManager] Could not read the old settings at {path}; starting from defaults", ex);
            return null;
        }
    }
}
