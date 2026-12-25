namespace CatModManager.PluginSdk;

/// <summary>
/// A folder worth offering to open. The shell collects these and decides where they appear —
/// the sidebar list, the menu, or both — so nothing that owns a folder has to know about either.
/// </summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IFolderTarget
{
    /// <summary>Short name as the user reads it, e.g. "Downloads".</summary>
    string Label { get; }

    /// <summary>
    /// Where it points right now, or null when there is nowhere to go — no game selected, no profile
    /// loaded, a plugin that has not resolved its path yet. Read every time it is shown, because a
    /// game switch changes the answer without the entry itself changing.
    /// </summary>
    string? Path { get; }

    /// <summary>Ascending; ties keep registration order. The shell's own folders sit on tens.</summary>
    int Order { get; }
}
