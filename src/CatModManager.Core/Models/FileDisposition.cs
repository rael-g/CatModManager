namespace CatModManager.Core.Models;

/// <summary>
/// What is to become of a file that appeared in the game folder during a session.
///
/// Nothing here is the absence of a decision — a path nobody has ruled on has no disposition at all,
/// and the file stays where it is until somebody says otherwise. Nothing here deletes, either: a
/// stored answer no longer named here fails to parse and reads as no answer, so the file is asked
/// about again.
/// </summary>
public enum FileDisposition
{
    /// <summary>
    /// Moves to the profile's overwrite folder and is deployed back to the same path on the next
    /// mount. For files a mod introduced and the user wants to keep.
    /// </summary>
    Capture,

    /// <summary>
    /// Left where it is and treated as a file of the game from then on — so a mod that later wants
    /// that path gets a backup of it, as it would for anything the game shipped.
    /// </summary>
    Ignore,
}

/// <summary>A remembered answer: the path it was given for, and what was decided.</summary>
public record FileDecision(string RelPath, FileDisposition Disposition);
