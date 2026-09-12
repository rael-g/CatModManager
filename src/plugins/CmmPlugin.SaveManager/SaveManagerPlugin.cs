using CatModManager.PluginSdk;
using CmmPlugin.SaveManager.Hooks;
using CmmPlugin.SaveManager.Services;
using CmmPlugin.SaveManager.Tabs;

namespace CmmPlugin.SaveManager;

public class SaveManagerPlugin : ICmmPlugin
{
    public string Id          => "save-manager";
    public string DisplayName => "Save Manager";
    public string Version     => typeof(SaveManagerPlugin).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    public string Author      => "CatModManager";

    public void Initialize(IPluginContext context)
    {
        var detector = new SaveDetector(context.Log, new WindowsUserFolders(new PhysicalFileService(), context.Log));
        detector.Load(context.AppDataPath);

        var backupService = new SaveBackupService(context.AppDataPath, context.Log);
        var settings      = new SaveManagerSettings(context.AppDataPath, context.Log);
        var autoSaver     = new AutoSaver(backupService, context.Log);
        var vm            = new SaveManagerTabViewModel(detector, backupService, settings, autoSaver, context.State, context.Log);
        var tab           = new SaveManagerInspectorTab(vm);
        var hook          = new SaveManagerLaunchHook(detector, backupService, settings, context.State, context.Log);

        context.Ui.RegisterInspectorTab(tab);
        context.Ui.RegisterGameLaunchHook(hook);

        // Between Downloads and App data, which is where a user looks for it. Read through the view
        // model rather than resolved here: it already answers for the game that is open, including
        // the folder the user chose by hand when the pattern found nothing.
        context.Ui.RegisterFolderTarget(new FolderTarget("Saves", () => vm.SaveFolder, 55));

        context.Log.Log($"[{DisplayName}] Initialized — {detector.Count} save-managed game(s) detected from definitions.");
    }
}

