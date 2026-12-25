using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>
/// The registrar one plugin is given. What it registers while starting is held until
/// <see cref="Started"/>, and dropped with everything after it by <see cref="Failed"/>.
/// </summary>
internal sealed class StartingPluginRegistrar(IPluginRegistrar host) : IPluginRegistrar
{
    private List<Action>? _held = [];
    private bool _failed;

    public void Started()
    {
        foreach (var registration in _held!) registration();
        _held = null;
    }

    public void Failed()
    {
        _failed = true;
        _held = null;
    }

    private void Register(Action registration)
    {
        if (_failed) return;

        if (_held is { } held) held.Add(registration);
        else registration();
    }

    public void RegisterInspectorTab(IInspectorTab tab) => Register(() => host.RegisterInspectorTab(tab));

    public void RegisterWorkspaceTab(IWorkspaceTab tab) => Register(() => host.RegisterWorkspaceTab(tab));

    public void RegisterInspectorSection(IInspectorSection section) =>
        Register(() => host.RegisterInspectorSection(section));

    public void RegisterModInstaller(IModInstaller installer) => Register(() => host.RegisterModInstaller(installer));

    public void RegisterPostInstallStage(IPostInstallStage stage) =>
        Register(() => host.RegisterPostInstallStage(stage));

    public void RegisterVfsLifecycleHook(IVfsLifecycleHook hook) =>
        Register(() => host.RegisterVfsLifecycleHook(hook));

    public void RegisterDeployPathRewriter(IDeployPathRewriter rewriter) =>
        Register(() => host.RegisterDeployPathRewriter(rewriter));

    public void RegisterGameLaunchHook(IGameLaunchHook hook) => Register(() => host.RegisterGameLaunchHook(hook));

    public void RegisterSidebarSection(ISidebarSection section) => Register(() => host.RegisterSidebarSection(section));

    public void RegisterSidebarAction(ISidebarAction action) => Register(() => host.RegisterSidebarAction(action));

    public void RegisterModAction(IModActionEntry action) => Register(() => host.RegisterModAction(action));

    public void RegisterFolderTarget(IFolderTarget target) => Register(() => host.RegisterFolderTarget(target));

    public void RegisterDownloadSource(IDownloadSource source) => Register(() => host.RegisterDownloadSource(source));

    public void RegisterRecipeReader(IRecipeReader reader) => Register(() => host.RegisterRecipeReader(reader));

    public void RegisterMenuAction(string menu, IMenuEntry entry) =>
        Register(() => host.RegisterMenuAction(menu, entry));

    public void SetFolderTargetGroup(string groupId, IEnumerable<IFolderTarget> targets)
    {
        var asked = targets.ToList();
        Register(() => host.SetFolderTargetGroup(groupId, asked));
    }
}
