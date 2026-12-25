using CatModManager.PluginSdk;
using CmmPlugin.REEngine.Services;

namespace CmmPlugin.REEngine;

public class REEnginePlugin : ICmmPlugin
{
    public void Initialize(IPluginContext ctx)
    {
        var pakOrder = new PakOrderRewriter(ctx.Log);
        ctx.Ui.RegisterDeployPathRewriter(pakOrder);
        ctx.Ui.RegisterVfsLifecycleHook(pakOrder);

        ctx.Log.Log($"[Capcom RE Engine] Initialized: RE2R, RE3R, RE7, RE Village, RE4R, RE9, DMC5, MH Rise, MH Wilds, DD2, SF6.");
    }
}
