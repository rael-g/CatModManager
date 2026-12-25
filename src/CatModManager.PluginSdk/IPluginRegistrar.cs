using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>Allows plugins to register extensions into the CMM shell.</summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IPluginRegistrar
{
    void RegisterInspectorTab(IInspectorTab tab);
    void RegisterWorkspaceTab(IWorkspaceTab tab);
    void RegisterInspectorSection(IInspectorSection section);
    void RegisterModInstaller(IModInstaller installer);
    void RegisterPostInstallStage(IPostInstallStage stage);
    void RegisterVfsLifecycleHook(IVfsLifecycleHook hook);
    void RegisterDeployPathRewriter(IDeployPathRewriter rewriter);
    void RegisterGameLaunchHook(IGameLaunchHook hook);
    void RegisterSidebarSection(ISidebarSection section);
    void RegisterSidebarAction(ISidebarAction action);
    void RegisterModAction(IModActionEntry action);
    void RegisterFolderTarget(IFolderTarget target);
    void RegisterDownloadSource(IDownloadSource source);
    void RegisterRecipeReader(IRecipeReader reader);

    /// <summary>
    /// Replaces every folder previously registered under <paramref name="groupId"/>.
    ///
    /// For a contributor whose folders are a set that changes rather than a path that moves — a
    /// game's mount points arrive and leave with the game, and <see cref="FolderTarget"/> resolving
    /// its path on each read does not cover a list that grows and shrinks.
    /// </summary>
    void SetFolderTargetGroup(string groupId, IEnumerable<IFolderTarget> targets);

    /// <summary>Adds an entry to a top menu.</summary>
    /// <param name="menu">
    /// The menu it belongs to, without the access-key underscore: "Game", "Mod", "Profile". A name
    /// that is not there yet opens a menu of its own.
    /// </param>
    void RegisterMenuAction(string menu, IMenuEntry entry);
}

