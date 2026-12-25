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
        var orders = new PluginOrders(loadOrder, detector, paths, context.ProfileData, context.Settings, context.State);
        var vm = new PluginsTabViewModel(orders, context.State);
        var tab = new PluginsInspectorTab(vm);
        var hook = new BethesdaLaunchHook(context.State, detector, paths, looseFiles);

        context.ProfileData.Gathering += profile =>
        {
            var (_, file) = orders.Find(context.State.GameExecutablePath, context.State.DataFolderPath,
                                        context.State.ActiveMods);
            if (file != null) orders.BringUpToDate(file, profile);
        };
        context.ProfileData.ForRecipes(orders.ForRecipe);
        context.State.ProfileChanged += _ => vm.Refresh();
        context.State.ModInstalled += (_, _) => vm.Refresh();

        context.Ui.RegisterInspectorTab(tab);
        context.Ui.RegisterGameLaunchHook(hook);
        context.Ui.RegisterVfsLifecycleHook(new BethesdaPluginOrderHook(orders, context.Log));

        context.Log.Log($"[{DisplayName}] Initialized — supports Skyrim, Fallout, Oblivion, Starfield and more.");
    }
}
