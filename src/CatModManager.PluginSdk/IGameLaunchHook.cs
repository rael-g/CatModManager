using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

[ImplementedBy(ImplementedBy.Plugins)]
public interface IGameLaunchHook
{
    Task OnBeforeLaunchAsync(LaunchContext ctx);
    Task OnAfterExitAsync(LaunchContext ctx);
}

