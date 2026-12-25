namespace CatModManager.PluginSdk;

/// <summary>A titled block in the sidebar, for what is worth having at hand on every screen.</summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface ISidebarSection
{
    string SectionId { get; }

    /// <summary>The heading above the block.</summary>
    string Title { get; }

    /// <summary>Ascending; ties keep registration order. CMM's own sections sit on tens.</summary>
    int Order { get; }

    /// <summary>
    /// Builds the block. The host casts the result to Avalonia.Controls.Control, and asks once per
    /// window.
    /// </summary>
    object CreateView();
}
