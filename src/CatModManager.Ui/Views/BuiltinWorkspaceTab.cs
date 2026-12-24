using System;
using System.Collections.Generic;
using Avalonia.Controls;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// One of the application's own workspace screens, contributed through the same interface a plugin
/// uses. The view is built once and kept: it binds to the view model, so what it shows changes
/// without it being rebuilt.
/// </summary>
internal sealed class BuiltinWorkspaceTab : IWorkspaceTab
{
    private readonly Func<Control> _build;
    private Control? _view;

    private BuiltinWorkspaceTab(string id, string label, Func<Control> build)
    {
        TabId    = id;
        TabLabel = label;
        _build   = build;
    }

    public string TabId    { get; }
    public string TabLabel { get; }

    public object CreateView() => _view ??= _build();

    /// <summary>
    /// The screens the application brings itself, in the order they are shown.
    ///
    /// A fresh set per call: the view each one caches belongs to one window, and a control cannot be
    /// in two.
    /// </summary>
    public static IReadOnlyList<IWorkspaceTab> Create(
        IModManagerState state, IDownloads downloads, IPluginLogger log) =>
    [
        new BuiltinWorkspaceTab("cmm.mods",      "MODS",      () => new ModListView()),
        new BuiltinWorkspaceTab("cmm.overrides", "OVERRIDES", () => new OverridesView { DataContext = new OverridesViewModel(state) }),
        new BuiltinWorkspaceTab("cmm.downloads", "DOWNLOADS",
            () => new DownloadsView { DataContext = new DownloadsViewModel(state, downloads, log) }),
    ];
}
