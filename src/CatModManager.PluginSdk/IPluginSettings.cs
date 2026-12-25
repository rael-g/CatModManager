namespace CatModManager.PluginSdk;

/// <summary>
/// The plugin's own preferences, kept by CMM and private to the plugin that was handed them.
/// Values are stored as JSON, so <typeparamref name="T"/> must survive a round trip through
/// <c>System.Text.Json</c>.
/// </summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IPluginSettings
{
    /// <summary>
    /// The value last stored under <paramref name="key"/>, or a fresh <typeparamref name="T"/> when
    /// there is none or it no longer reads as one. Never null, and reading never writes.
    /// </summary>
    T Get<T>(string key) where T : class, new();

    /// <summary>
    /// Stores <paramref name="value"/> under <paramref name="key"/> and writes it out before
    /// returning. A failed write is logged and leaves the value in memory for this session.
    /// </summary>
    void Set<T>(string key, T value) where T : class;
}
