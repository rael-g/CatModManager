namespace CatModManager.PluginSdk;

/// <summary>
/// Adds a screen to the workspace, beside the mod list rather than inside it.
///
/// For what the user works on, as opposed to what he selected: the inspector answers questions
/// about one mod, and this answers questions that are not about a mod at all.
/// </summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IWorkspaceTab
{
    string TabId    { get; }
    string TabLabel { get; }

    /// <summary>
    /// Creates (or returns a cached) view for this screen. The host casts the returned object to
    /// Avalonia.Controls.Control. Plugins that create UI still reference Avalonia — the SDK does not.
    /// </summary>
    object CreateView();
}
