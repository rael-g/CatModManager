using CatModManager.PluginSdk;
using CmmPlugin.REEngine.Services;

namespace CmmPlugin.REEngine;

public class REEnginePlugin : ICmmPlugin
{
    public string Id          => "capcom-re-engine";
    public string DisplayName => "Capcom RE Engine";
    public string Version     => typeof(REEnginePlugin).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    public string Author      => "CatModManager";

    public void Initialize(IPluginContext ctx)
    {
        var pakOrder = new PakOrderRewriter(ctx.Log);
        ctx.Ui.RegisterDeployPathRewriter(pakOrder);
        ctx.Ui.RegisterVfsLifecycleHook(pakOrder);

        ctx.Log.Log($"[{DisplayName}] Initialized — RE2R, RE3R, RE7, RE Village, RE4R, RE9, DMC5, MH Rise, MH Wilds, DD2, SF6.");
    }
}
