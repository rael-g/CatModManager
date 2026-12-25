using System;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Services;

namespace CmmPlugin.BethesdaTools.Hooks;

/// <summary>Writes plugins.txt with the order of the profile about to be mounted.</summary>
public class BethesdaPluginOrderHook(PluginOrders orders, IPluginLogger log) : IVfsLifecycleHook
{
    private const string NotWritten = "plugins.txt was not written: the game will use the order it had.";

    public Task OnBeforeMountAsync(MountInfo info)
    {
        try
        {
            orders.BeforeMount(info.GameExecutablePath, info.GameFolderPath);
            var (_, file) = orders.Find(info.GameExecutablePath, info.GameFolderPath, info.ActiveMods);
            if (file != null && info.ProfileId != 0 && !orders.Mount(file, info.ProfileId))
                info.Warn(NotWritten);
        }
        catch (Exception ex)
        {
            log.LogError("[BethesdaTools] Failed to apply the plugin order", ex);
            info.Warn(NotWritten);
        }

        return Task.CompletedTask;
    }

    public Task OnAfterUnmountAsync(string mountPath)
    {
        orders.AfterUnmount(mountPath);
        return Task.CompletedTask;
    }
}
