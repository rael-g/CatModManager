using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;

namespace CatModManager.Capabilities;

/// <summary>
/// The place a panel opens for blocks somebody else contributes. Put one where the blocks belong —
/// inside the scrolling content, not under a footer of buttons — and it stays empty and invisible
/// until something fills it.
///
/// A panel with no <see cref="CmmSectionHost"/> takes no contributions. That is the answer, not an
/// oversight: appending to the bottom of a layout nobody designed for it puts a paragraph below the
/// delete button.
/// </summary>
public class CmmSectionHost : StackPanel
{
    public CmmSectionHost()
    {
        Spacing     = 20;
        Orientation = Orientation.Vertical;
        IsVisible   = false;
    }
}

/// <summary>
/// Filling the <see cref="CmmSectionHost"/> of a view with contributed blocks.
///
/// Call <see cref="Fill"/> whenever what the blocks describe changes. Rebuilding is cheaper than
/// keeping track, for the same reason it is in <see cref="ContributedMenu"/>: which blocks apply
/// depends on the selection.
/// </summary>
public static class ContributedSections
{
    /// <param name="view">The contributed-to view. Searched for its host; without one, nothing happens.</param>
    /// <param name="sections">In the order they should read.</param>
    public static void Fill(Control view, IEnumerable<Control> sections)
    {
        // Logical tree: a tab's view is filled as it is built, before anything attaches it to a
        // window, and until then it has no visual tree to search.
        var host = view as CmmSectionHost
                ?? view.GetLogicalDescendants().OfType<CmmSectionHost>().FirstOrDefault();

        if (host == null) return;

        host.Children.Clear();
        foreach (var section in sections) host.Children.Add(section);
        host.IsVisible = host.Children.Count > 0;
    }
}
