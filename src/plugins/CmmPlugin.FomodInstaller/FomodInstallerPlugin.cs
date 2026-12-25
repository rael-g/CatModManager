using CatModManager.PluginSdk;

namespace CmmPlugin.FomodInstaller;

public class FomodInstallerPlugin : ICmmPlugin
{
    public void Initialize(IPluginContext ctx)
    {
        var installer = new FomodModInstaller(ctx.Log, ctx.ArchiveExtractor);
        ctx.Ui.RegisterModInstaller(installer);

        ctx.Log.Log($"[FOMOD Installer] Initialized: FOMOD archives will show the installation wizard.");
    }
}
