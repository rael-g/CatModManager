namespace CatModManager.PluginSdk;

/// <summary>
/// Adds a block to a tab of the inspector that already exists, rather than a tab of its own.
///
/// For a contributor with a paragraph to say about the mod. A whole tab for one line turns the
/// inspector into a row of tabs with a paragraph each, and the reader has to find which one holds
/// the sentence.
///
/// A tab only takes sections if it makes room for them; see <see cref="TabId"/>.
/// </summary>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IInspectorSection
{
    string SectionId { get; }

    /// <summary>
    /// The <see cref="IInspectorTab.TabId"/> this block lands in — <c>cmm.info</c> for the built-in
    /// INFO tab.
    ///
    /// Naming a tab that does not exist, or one that has nowhere to put a section, shows nothing.
    /// The contribution is not an error and the tab is not altered to accommodate it.
    /// </summary>
    string TabId { get; }

    /// <summary>
    /// Position among the sections of the same tab, low first. Ties keep registration order, which
    /// is the order plugins loaded in — not something to rely on.
    /// </summary>
    int Order { get; }

    /// <summary>Whether this section has anything to say about the given selection.</summary>
    bool IsVisible(IModInfo? selectedMod);

    /// <summary>
    /// Builds the block's content. The host casts the result to Avalonia.Controls.Control.
    ///
    /// Called again on every selection change, so a section that shows the mod's data does not have
    /// to watch for it. Returning a cached control is fine only if it binds rather than reads.
    /// </summary>
    object CreateView(IModInfo? mod);
}
