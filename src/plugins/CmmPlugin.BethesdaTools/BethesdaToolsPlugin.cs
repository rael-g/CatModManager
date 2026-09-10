using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Hooks;
using CmmPlugin.BethesdaTools.Services;
using CmmPlugin.BethesdaTools.Tabs;

namespace CmmPlugin.BethesdaTools;

public class BethesdaToolsPlugin : ICmmPlugin
{
    public string Id => "bethesda-tools";
    public string DisplayName => "Bethesda Tools";
    public string Version => typeof(BethesdaToolsPlugin).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    public string Author => "CatModManager";

    public void Initialize(IPluginContext context)
    {
        var fileService = new PhysicalFileService();
        var detector = new BethesdaDetector(fileService);
        var paths = new GamePathResolver(fileService, context.Log);
        var looseFiles = new LooseFilesIniService(fileService, context.Log);

        var loadOrder = new LoadOrderService(context.Log, fileService);
        var vm = new PluginsTabViewModel(loadOrder, context.State, context.Log, detector, paths);
        var tab = new PluginsInspectorTab(vm);
        var hook = new BethesdaLaunchHook(loadOrder, context.State, context.Log, detector, paths, looseFiles);

        // No mod installer is registered here on purpose. Mount points already say where a mod
        // goes, and an installer that guesses instead — stripping a lone top-level folder as
        // "packaging", or a "Data/" prefix — relocates files silently and invisibly: a mod shipping
        // only SFSE/ loses that folder and leaves a Plugins/x.dll nothing loads. An oddly laid out
        // archive is corrected in the mod's install folder, where it can be seen and undone.
        // Without routing, archives extract verbatim through InstallModAsync.

        // Both events change which plugins exist on disk, so the tab has to re-scan or it keeps
        // showing a stale load order.
        context.State.ProfileChanged += _ => vm.Refresh();
        context.State.ModInstalled += (_, _) => vm.Refresh();

        context.Ui.RegisterInspectorTab(tab);
        context.Ui.RegisterGameLaunchHook(hook);

        context.Log.Log($"[{DisplayName}] Initialized — supports Skyrim, Fallout, Oblivion, Starfield and more.");
    }
}
