using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;

namespace CatModManager.Capabilities;

/// <summary>
/// One entry somebody else wants in a menu we own.
/// </summary>
/// <param name="Label">As the user reads it.</param>
/// <param name="IsEnabled">
/// Asked as the menu opens, not when it was built: "back up the saves" needs a game open, and menus
/// are built at startup with none.
/// </param>
/// <param name="RunAsync">
/// What it does, and optionally a line for the status bar. A thrown exception is caught and
/// reported rather than reaching the UI thread.
/// </param>
public sealed record MenuEntry(string Label, Func<bool> IsEnabled, Func<Task<string?>> RunAsync)
{
    public MenuEntry(string label, Func<bool> isEnabled, Func<Task> run)
        : this(label, isEnabled, async () => { await run(); return null; }) { }

    /// <summary>Entries of the same section are kept together, with a separator between sections.</summary>
    public string Section { get; init; } = "";

    /// <summary>Whether running it destroys something, for a host that shows the difference.</summary>
    public bool IsDestructive { get; init; }

    /// <summary>For a label that changes while the entry stays, such as Mount and Unmount.</summary>
    public Func<string>? LabelNow { get; init; }

    public string? ToolTip { get; init; }

    /// <summary>What a submenu opens onto, asked as the menu holding it is filled. Null for an entry that runs.</summary>
    public Func<IReadOnlyList<MenuEntry>>? Items { get; init; }

    /// <summary>Runs it, sending its line, or its failure, to the status bar.</summary>
    public async Task InvokeAsync(Action<string> status, Action<string, Exception> logError)
    {
        try
        {
            if (await RunAsync() is { Length: > 0 } message) status(message);
        }
        catch (Exception ex)
        {
            logError(Label, ex);
            status($"ERROR: {ex.Message}");
        }
    }

    /// <summary>An entry that opens onto others. It is greyed out while it has none.</summary>
    public static MenuEntry Submenu(string label, Func<IReadOnlyList<MenuEntry>> items) =>
        new(label, () => items().Count > 0, () => Task.FromResult<string?>(null)) { Items = items };
}

/// <summary>
/// Putting contributed entries into a menu that already has entries of its own, and taking them back
/// out again on the next open.
///
/// Call <see cref="Fill"/> every time the menu is about to open. Rebuilding is cheaper than keeping
/// track: which entries apply depends on what is selected, and by the time that has changed the
/// bookkeeping to patch the difference costs more than the handful of <c>MenuItem</c>s.
/// </summary>
public static class ContributedMenu
{
    private static readonly AttachedProperty<string?> SourceProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Source", typeof(ContributedMenu));

    /// <param name="into">The menu or submenu receiving the entries.</param>
    /// <param name="status">Given the line an entry wants in the status bar, and the failures.</param>
    /// <param name="logError">Given the label that failed and why.</param>
    /// <param name="source">
    /// Whose entries these are. Filling replaces only what the same source put there before, in the
    /// place it was, so several can share a menu.
    /// </param>
    /// <returns>
    /// Re-asks the entries for their label, whether they can be used and what their submenus hold,
    /// without replacing them. For a menu whose entries are fixed but whose answers are not: hand it
    /// to <see cref="OnOpening"/>, rather than filling again while the menu is on its way up.
    /// </returns>
    public static Action Fill(ItemsControl into, IEnumerable<MenuEntry> entries,
                              Action<string> status, Action<string, Exception> logError,
                              string source = "")
    {
        var stale = into.Items.OfType<Control>().Where(c => c.GetValue(SourceProperty) == source).ToList();
        int at    = stale.Count > 0 ? into.Items.IndexOf(stale[0]) : into.Items.Count;
        foreach (var item in stale) into.Items.Remove(item);

        var built = new List<(MenuEntry Entry, MenuItem Item)>();
        foreach (var section in entries.GroupBy(e => e.Section))
        {
            if (at > 0) Insert(new Separator());

            foreach (var entry in section)
            {
                var item = Build(entry, status, logError);
                Insert(item);
                built.Add((entry, item));
            }
        }

        void Insert(Control item)
        {
            item.SetValue(SourceProperty, source);
            into.Items.Insert(at++, item);
        }

        return () =>
        {
            foreach (var (entry, item) in built) Ask(entry, item, status, logError);
        };
    }

    /// <summary>
    /// Runs <paramref name="refresh"/> as a menu opens, and not as a submenu inside it does: replacing
    /// a submenu's items while it is opening closes it.
    /// </summary>
    public static void OnOpening(MenuItem menu, Action refresh) =>
        menu.SubmenuOpened += (_, e) => { if (ReferenceEquals(e.Source, menu)) refresh(); };

    private static void Ask(MenuEntry entry, MenuItem item, Action<string> status,
                            Action<string, Exception> logError)
    {
        item.Header    = entry.LabelNow?.Invoke() ?? entry.Label;
        item.IsEnabled = entry.IsEnabled();
        if (entry.Items is { } items) Fill(item, items(), status, logError);
    }

    private static MenuItem Build(MenuEntry entry, Action<string> status,
                                  Action<string, Exception> logError)
    {
        var item = new MenuItem();
        Ask(entry, item, status, logError);

        if (entry.ToolTip is { } tip) ToolTip.SetTip(item, tip);
        if (entry.Items is null) item.Click += async (_, _) => await entry.InvokeAsync(status, logError);

        return item;
    }
}
