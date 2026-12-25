using CatModManager.PluginSdk;
using Greetings;

namespace OlderPlugin;

public sealed class Plugin : ICmmPlugin
{
    public void Initialize(IPluginContext context) => context.Log.Log($"Older says {Greeting.Text}");
}
