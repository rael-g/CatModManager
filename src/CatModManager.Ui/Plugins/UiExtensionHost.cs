using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Plugins;

/// <summary>The entries contributed to one top-level menu, in the order they should appear.</summary>
public sealed record MenuGroup(string Menu, IReadOnlyList<IMenuEntry> Entries);

/// <summary>
/// Registry for all extensions contributed by plugins.
/// Implements IPluginRegistrar (plugin-facing) and exposes internal collections for the host.
/// </summary>
public class UiExtensionHost : IPluginRegistrar
{
    public ObservableCollection<IInspectorTab>     InspectorTabs         { get; } = new();
    public ObservableCollection<IWorkspaceTab>     WorkspaceTabs         { get; } = new();
    public ObservableCollection<IInspectorSection> InspectorSections     { get; } = new();
    public ObservableCollection<ISidebarAction> SidebarActionsObservable { get; } = new();
    public ObservableCollection<IFolderTarget>  FolderTargets            { get; } = new();

    private readonly List<IDownloadSource>    _downloadSources = new();
    private readonly List<IRecipeReader>      _recipeReaders  = new();
    private readonly List<IModInstaller>      _modInstallers  = new();
    private readonly List<IPostInstallStage>  _postInstallStages = new();
    private readonly List<IVfsLifecycleHook>  _vfsHooks       = new();
    private readonly List<IDeployPathRewriter> _pathRewriters = new();
    private readonly List<IGameLaunchHook>    _launchHooks    = new();
    private readonly List<ISidebarSection>    _sidebarSections = new();
    private readonly List<ISidebarAction>     _sidebarActions = new();
    private readonly List<IModActionEntry>    _modActions     = new();
    private readonly List<(string Menu, IMenuEntry Entry)> _menuActions = new();

    public IReadOnlyList<IDownloadSource>    DownloadSources    => _downloadSources;
    public IReadOnlyList<IRecipeReader>      RecipeReaders      => _recipeReaders;
    public IReadOnlyList<IModInstaller>      ModInstallers      => _modInstallers;
    public IReadOnlyList<IPostInstallStage>  PostInstallStages  => _postInstallStages;
    public IReadOnlyList<IVfsLifecycleHook>  VfsHooks           => _vfsHooks;
    public IReadOnlyList<IDeployPathRewriter> PathRewriters     => _pathRewriters;
    public IReadOnlyList<IGameLaunchHook>    LaunchHooks        => _launchHooks;
    public IReadOnlyList<ISidebarSection>    SidebarSections    => _sidebarSections.OrderBy(s => s.Order).ToList();
    public IReadOnlyList<ISidebarAction>     SidebarActions     => _sidebarActions;
    public IReadOnlyList<IModActionEntry>    ModActions         => _modActions;

    /// <summary>
    /// Menu entries grouped by the menu they asked for, sections together and each sorted by
    /// <see cref="IMenuEntry.Order"/>. Menus and sections keep registration order, so CMM's come
    /// before a plugin's.
    /// </summary>
    public IReadOnlyList<MenuGroup> MenuActionsByMenu =>
        _menuActions.GroupBy(a => a.Menu, a => a.Entry)
                    .Select(menu => new MenuGroup(menu.Key, menu.GroupBy(e => e.Section)
                        .SelectMany(section => section.OrderBy(e => e.Order)).ToList()))
                    .ToList();

    /// <summary>
    /// Whose registrations to record while it is set. The loader sets it while it hands over what a
    /// plugin registered in <c>Initialize</c>; a plugin never sees it, and one registering later than
    /// that is counted under nobody rather than under whoever happened to load last.
    /// </summary>
    public string? AttributingTo { get; set; }

    private readonly Dictionary<string, List<string>> _contributions = new();

    /// <summary>
    /// What each plugin put into the UI, by plugin id, in the order it asked. Repeats: two tabs read
    /// as two entries, because "what it contributed" is a count, not a set of capabilities.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Contributions =>
        _contributions.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value);

    /// <summary>
    /// What a plugin contributed, counted and read back: "2 inspector tabs · 1 installer". Empty for
    /// a plugin that registered nothing.
    /// </summary>
    public string DescribeContributions(string pluginId)
    {
        if (!_contributions.TryGetValue(pluginId, out var what)) return string.Empty;

        return string.Join(" · ", what
            .GroupBy(w => w)
            .Select(g => g.Count() == 1 ? $"1 {g.Key}" : $"{g.Count()} {g.Key}s"));
    }

    private void Note(string what)
    {
        if (AttributingTo is not { Length: > 0 } id) return;

        if (!_contributions.TryGetValue(id, out var list))
            _contributions[id] = list = new List<string>();

        list.Add(what);
    }

    public void RegisterInspectorTab(IInspectorTab tab)
    {
        InspectorTabs.Add(tab);
        Note("inspector tab");
    }

    public void RegisterWorkspaceTab(IWorkspaceTab tab)
    {
        WorkspaceTabs.Add(tab);
        Note("workspace tab");
    }

    public void RegisterInspectorSection(IInspectorSection section)
    {
        InspectorSections.Add(section);
        Note("inspector section");
    }

    public void RegisterModInstaller(IModInstaller installer)
    {
        _modInstallers.Add(installer);
        Note("installer");
    }

    public void RegisterPostInstallStage(IPostInstallStage stage)
    {
        _postInstallStages.Add(stage);
        Note("post-install stage");
    }

    public void RegisterVfsLifecycleHook(IVfsLifecycleHook hook)
    {
        _vfsHooks.Add(hook);
        Note("mount hook");
    }

    public void RegisterDeployPathRewriter(IDeployPathRewriter rewriter)
    {
        _pathRewriters.Add(rewriter);
        Note("path rewriter");
    }

    public void RegisterGameLaunchHook(IGameLaunchHook hook)
    {
        _launchHooks.Add(hook);
        Note("launch hook");
    }

    public void RegisterDownloadSource(IDownloadSource source)
    {
        _downloadSources.Add(source);
        Note("download source");
    }

    public void RegisterRecipeReader(IRecipeReader reader)
    {
        _recipeReaders.Add(reader);
        Note("recipe reader");
    }

    public void RegisterModAction(IModActionEntry action)
    {
        _modActions.Add(action);
        Note("mod action");
    }

    public void RegisterMenuAction(string menu, IMenuEntry entry)
    {
        _menuActions.Add((menu, entry));
        Note("menu entry");
    }

    public void RegisterSidebarSection(ISidebarSection section)
    {
        _sidebarSections.Add(section);
        Note("sidebar section");
    }

    public void RegisterSidebarAction(ISidebarAction action)
    {
        _sidebarActions.Add(action);
        SidebarActionsObservable.Add(action);
        Note("sidebar action");
    }

    private readonly Dictionary<string, List<IFolderTarget>> _folderGroups = new();

    /// <summary>
    /// Inserts by <see cref="IFolderTarget.Order"/> so a plugin lands where it asked to, and not at
    /// the end because it loaded last. Equal orders keep registration order.
    /// </summary>
    public void RegisterFolderTarget(IFolderTarget target)
    {
        int at = 0;
        while (at < FolderTargets.Count && FolderTargets[at].Order <= target.Order) at++;
        FolderTargets.Insert(at, target);
        Note("folder target");
    }

    public void SetFolderTargetGroup(string groupId, IEnumerable<IFolderTarget> targets)
    {
        if (_folderGroups.TryGetValue(groupId, out var previous))
            foreach (var stale in previous) FolderTargets.Remove(stale);

        var replacement = targets.ToList();
        foreach (var target in replacement) RegisterFolderTarget(target);

        _folderGroups[groupId] = replacement;
    }
}
