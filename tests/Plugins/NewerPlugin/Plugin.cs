using CatModManager.PluginSdk;
using Greetings;

namespace NewerPlugin;

public sealed class Plugin : ICmmPlugin
{
    public void Initialize(IPluginContext context) => context.Log.Log($"Newer says {Greeting.Text}");
}
