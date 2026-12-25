using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>
/// Something in one of the window's top menus: an <see cref="IMenuAction"/> or an
/// <see cref="IMenuSubmenu"/>. Every property is asked again each time the menu opens.
/// </summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IMenuEntry
{
    /// <summary>As the user reads it. An underscore marks the access key.</summary>
    string Label { get; }

    /// <summary>
    /// Entries of the same section are kept together, with a separator between sections. Sections
    /// appear in the order they were first registered.
    /// </summary>
    string Section => "";

    /// <summary>Ascending within the section; ties keep registration order.</summary>
    int Order => 0;

    /// <summary>
    /// Whether it can be used right now. False greys it out rather than hiding it: an entry that
    /// comes and goes is one the user cannot learn.
    /// </summary>
    bool IsEnabled => true;

    string? ToolTip => null;
}

/// <summary>A menu entry that does something.</summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IMenuAction : IMenuEntry
{
    /// <summary>Runs the entry. A thrown exception reaches the log and the status bar.</summary>
    Task ExecuteAsync();
}

/// <summary>A menu entry that opens onto others. It is greyed out while it has none.</summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IMenuSubmenu : IMenuEntry
{
    IReadOnlyList<IMenuEntry> Items { get; }
}

/// <summary>An <see cref="IMenuAction"/> made of what it is called and what it runs.</summary>
public sealed class MenuAction(Func<string> label, Func<Task> run, Func<bool>? isEnabled = null) : IMenuAction
{
    public MenuAction(string label, Func<Task> run, Func<bool>? isEnabled = null)
        : this(() => label, run, isEnabled) { }

    public string  Label     => label();
    public string  Section   { get; init; } = "";
    public int     Order     { get; init; }
    public bool    IsEnabled => isEnabled?.Invoke() ?? true;
    public string? ToolTip   { get; init; }

    public Task ExecuteAsync() => run();
}

/// <summary>An <see cref="IMenuSubmenu"/> whose entries are asked for each time it is shown.</summary>
public sealed class MenuSubmenu(string label, Func<IEnumerable<IMenuEntry>> items) : IMenuSubmenu
{
    public string Label   => label;
    public string Section { get; init; } = "";
    public int    Order   { get; init; }

    public IReadOnlyList<IMenuEntry> Items => [.. items()];
}
