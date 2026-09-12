namespace CatModManager.PluginSdk;

/// <summary>Allows plugins to register extensions into the CMM shell.</summary>
public interface IPluginRegistrar
{
    void RegisterInspectorTab(IInspectorTab tab);
    void RegisterModInstaller(IModInstaller installer);
    void RegisterPostInstallStage(IPostInstallStage stage);
    void RegisterVfsLifecycleHook(IVfsLifecycleHook hook);
    void RegisterGameLaunchHook(IGameLaunchHook hook);
    void RegisterSidebarAction(ISidebarAction action);
    void RegisterModContextAction(IModContextAction action);
    void RegisterFolderTarget(IFolderTarget target);
    void RegisterMenuAction(IMenuAction action);
}

