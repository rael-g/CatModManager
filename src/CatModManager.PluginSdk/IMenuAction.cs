using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>
/// An entry in the window's top menu. It lands inside an existing menu when <see cref="Menu"/> names
/// one, and opens a menu of its own when it does not — a plugin that owns a whole subject gets to
/// say so, instead of every contribution piling into one "Plugins" drawer.
/// </summary>
public interface IMenuAction
{
    /// <summary>
    /// The top-level menu this belongs to, without the access-key underscore: "Game", "Mod",
    /// "Profile", or a new name.
    /// </summary>
    string Menu { get; }

    /// <summary>Entry label as the user reads it.</summary>
    string Label { get; }

    /// <summary>Ascending within the menu; ties keep registration order.</summary>
    int Order { get; }

    /// <summary>
    /// Whether it can be used right now. False greys it out rather than hiding it: an entry that
    /// comes and goes is one the user cannot learn.
    /// </summary>
    bool IsEnabled { get; }

    /// <summary>Runs the entry. A thrown exception reaches the log and the status bar.</summary>
    Task ExecuteAsync();
}
