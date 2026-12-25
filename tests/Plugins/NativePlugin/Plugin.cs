using CatModManager.PluginSdk;
using Microsoft.Data.Sqlite;

namespace NativePlugin;

public sealed class Plugin : ICmmPlugin
{
    public void Initialize(IPluginContext context)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        context.Log.Log($"Native runs SQLite {connection.ServerVersion[..1]}");
    }
}
