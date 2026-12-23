using System;
using System.Collections.Generic;
using Avalonia.Controls;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views.Inspector;

/// <summary>
/// One of the application's own inspector tabs, contributed through the same interface a plugin
/// uses. The view is built once and kept: it binds to its view model, so a new selection changes
/// what it shows without it being rebuilt.
/// </summary>
internal sealed class BuiltinInspectorTab : IInspectorTab
{
    private readonly Func<Control> _build;
    private Control? _view;

    private BuiltinInspectorTab(string id, string label, Func<Control> build)
    {
        TabId    = id;
        TabLabel = label;
        _build   = build;
    }

    public string TabId    { get; }
    public string TabLabel { get; }

    public bool IsVisible(IModInfo? selectedMod) => true;

    public object CreateView(IModInfo? mod) => _view ??= _build();

    /// <summary>
    /// The tabs the application brings itself, in the order they are shown.
    ///
    /// A fresh set per call: the view each one caches belongs to one window, and a control cannot be
    /// in two.
    /// </summary>
    public static IReadOnlyList<IInspectorTab> Create(
        InfoTabViewModel info, FilesTabViewModel files, ToolsTabViewModel tools, LogTabViewModel log) =>
    [
        new BuiltinInspectorTab("cmm.info",  "INFO",  () => new InfoTabView  { DataContext = info }),
        new BuiltinInspectorTab("cmm.files", "FILES", () => new FilesTabView { DataContext = files }),
        new BuiltinInspectorTab("cmm.tools", "TOOLS", () => new ToolsTabView { DataContext = tools }),
        new BuiltinInspectorTab("cmm.log",   "LOG",   () => new LogTabView   { DataContext = log }),
    ];
}
