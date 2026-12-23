using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;

namespace CatModManager.Capabilities;

/// <summary>
/// The same entries <see cref="ContributedMenu"/> puts in a menu, laid out as buttons: one row per
/// section, and a menu dropping from the button for an entry that opens onto others. Entries that
/// cannot be used are left out.
/// </summary>
public static class ContributedButtons
{
    /// <summary>Replaces everything in <paramref name="into"/>.</summary>
    /// <param name="status">Given the line an entry wants in the status bar, and the failures.</param>
    /// <param name="logError">Given the label that failed and why.</param>
    public static void Fill(Panel into, IEnumerable<MenuEntry> entries,
                            Action<string> status, Action<string, Exception> logError)
    {
        into.Children.Clear();

        foreach (var section in entries.Where(e => e.IsEnabled()).GroupBy(e => e.Section))
        {
            var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
            foreach (var entry in section) row.Children.Add(Build(entry, status, logError));
            into.Children.Add(row);
        }
    }

    private static Button Build(MenuEntry entry, Action<string> status, Action<string, Exception> logError)
    {
        var button = new Button { Content = entry.Label, FontSize = 11 };
        if (entry.IsDestructive) button.Classes.Add("cmm-danger-outline");

        if (entry.Items is { } items)
        {
            button.Content = entry.Label + " \u25BE";
            var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
            button.Click += (_, _) =>
            {
                ContributedMenu.Fill(menu, items(), status, logError);
                menu.Open(button);
            };
        }
        else button.Click += async (_, _) => await entry.InvokeAsync(status, logError);

        return button;
    }
}
