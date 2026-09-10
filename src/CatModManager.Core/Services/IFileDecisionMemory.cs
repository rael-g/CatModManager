using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>
/// What the user has already said about files that appear in the game folder, so the question is
/// asked once instead of every session.
///
/// Kept per game, not per profile: the tool that writes the file is installed against the game, and
/// asking again for each new profile would be the same question in different clothes.
/// </summary>
public interface IFileDecisionMemory
{
    /// <summary>
    /// Every decision recorded for <paramref name="gameId"/>, ready to answer for a path and its
    /// descendants. Loaded whole because the set is a dozen rows and a session asks it thousands of
    /// questions.
    /// </summary>
    Task<FileDecisionSet> LoadAsync(long gameId);

    /// <summary>
    /// Records <paramref name="disposition"/> for <paramref name="relPath"/>, replacing whatever was
    /// decided for that exact path before. A decision on an ancestor is left alone — the new, more
    /// specific one wins over it wherever both apply.
    /// </summary>
    Task RememberAsync(long gameId, string relPath, FileDisposition disposition);

    /// <summary>
    /// Drops the decision recorded for exactly <paramref name="relPath"/>. The path goes back to
    /// being answered by an ancestor, or to being asked about again.
    /// </summary>
    Task ForgetAsync(long gameId, string relPath);
}
