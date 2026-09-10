namespace CatModManager.Core.Models;

/// <summary>
/// What is to become of a file that appeared in the game folder during a session.
///
/// Nothing here is the absence of a decision — a path nobody has ruled on has no disposition at all,
/// and the file stays where it is until somebody says otherwise.
/// </summary>
public enum FileDisposition
{
    /// <summary>
    /// Moves to the profile's overwrite folder and is deployed back to the same path on the next
    /// mount. For files a mod introduced and the user wants to keep.
    /// </summary>
    Capture,

    /// <summary>
    /// Deleted. The only disposition with no way back, which is why every removal is logged with
    /// path and size, and why the rules that cause one can be inspected and undone.
    /// </summary>
    Discard,

    /// <summary>
    /// Left where it is and treated as a file of the game from then on — so a mod that later wants
    /// that path gets a backup of it, as it would for anything the game shipped.
    /// </summary>
    Ignore,
}

/// <summary>A remembered answer: the path it was given for, and what was decided.</summary>
public record FileDecision(string RelPath, FileDisposition Disposition);
