namespace CatModManager.PluginSdk;

/// <summary>
/// Claims the paths a component writes among the user's files.
///
/// Anything that reads a folder the user also fills — the mods folder above all — has to tell the
/// user's content apart from our own bookkeeping. Asking here is how: the component that invented
/// the naming is the one that answers, so nobody else repeats the convention and nobody else has to
/// be edited when it changes.
///
/// Implement this next to the code that creates the paths, never next to the code that skips them.
/// </summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IManagedPath
{
    /// <summary>
    /// Whether the given path is this component's own, rather than something the user put there.
    ///
    /// Answer from the path alone: it is asked while walking a directory, for entries that may have
    /// already been deleted, so it must not touch the filesystem and must not throw.
    /// </summary>
    bool Owns(string path);
}
