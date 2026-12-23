using System.Linq;
using CatModManager.Capabilities;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.Views;

/// <summary>Turns a registered top-menu entry into one the menu kit can show.</summary>
internal static class TopMenuEntries
{
    public static MenuEntry From(IMenuEntry entry)
    {
        var shown = entry switch
        {
            IMenuSubmenu submenu => MenuEntry.Submenu(entry.Label, () => submenu.Items.Select(From).ToList()),
            IMenuAction action   => new MenuEntry(entry.Label, () => entry.IsEnabled, action.ExecuteAsync),
            _                    => new MenuEntry(entry.Label, () => false, () => System.Threading.Tasks.Task.CompletedTask),
        };

        return shown with { Section = entry.Section, ToolTip = entry.ToolTip, LabelNow = () => entry.Label };
    }
}
