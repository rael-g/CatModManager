using System;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CmmPlugin.SaveManager.Tabs;

namespace CmmPlugin.SaveManager;

/// <summary>
/// An entry in the window's own "Saves" menu. Managing saves is not something done while a mod is
/// selected, which is the only place the inspector tab can be reached from.
/// </summary>
internal sealed class SaveMenuAction : IMenuAction
{
    private readonly Func<bool> _enabled;
    private readonly Func<Task> _run;

    public string Menu  => "Saves";
    public string Label { get; }
    public int    Order { get; }
    public bool   IsEnabled => _enabled();

    public SaveMenuAction(string label, int order, Func<bool> enabled, Func<Task> run)
    {
        Label    = label;
        Order    = order;
        _enabled = enabled;
        _run     = run;
    }

    public Task ExecuteAsync() => _run();
}
