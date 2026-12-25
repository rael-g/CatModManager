using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

[ImplementedBy(ImplementedBy.Plugins)]
public interface IVfsLifecycleHook
{
    Task OnBeforeMountAsync(MountInfo info);
    Task OnAfterUnmountAsync(string mountPath);
}

