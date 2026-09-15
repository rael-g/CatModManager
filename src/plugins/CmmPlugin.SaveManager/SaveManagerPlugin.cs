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

        // A menu of its own, because managing saves is not something done while a mod is selected —
        // and the inspector tab is reachable from nowhere else.
        context.Ui.RegisterMenuAction(new SaveMenuAction(
            "_Back Up Saves Now", 10, () => vm.SaveFolder != null, () => vm.SaveCommand.ExecuteAsync(null)));
        context.Ui.RegisterMenuAction(new SaveMenuAction(
            "_Rescan Save Folder", 20, () => true, () => { vm.Refresh(); return Task.CompletedTask; }));

        context.Log.Log($"[{DisplayName}] Initialized — {detector.Count} save-managed game(s) detected from definitions.");
    }
}

