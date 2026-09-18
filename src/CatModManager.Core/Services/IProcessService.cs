using System;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Core.Services;

/// <summary>
/// What became of a start request.
///
/// <see cref="Started"/> and <see cref="GameObserved"/> are genuinely different answers, and
/// conflating them is what let a failed launch look like a successful one: starting Steam succeeds
/// even when Steam then refuses to run the game, so the only evidence the game actually ran is
/// having seen its process.
/// </summary>
/// <param name="Started">The process was created.</param>
/// <param name="GameObserved">
/// A process was seen running under the watched folder, and waited on until it exited. False when
/// nothing was watched for, and also when the watch gave up without ever seeing one.
/// </param>
/// <param name="Exited">
/// Completes when the started process does, or null when there is nothing to wait on. The call
/// The call itself does not wait — a tool is handed over and the caller freed — so this is how a
/// caller that does care about the tool closing, in order to undo a mount it made for it, finds
/// out without blocking on it.
/// </param>
public readonly record struct ProcessRunResult(bool Started, bool GameObserved, Task? Exited = null)
{
    public static implicit operator bool(ProcessRunResult r) => r.Started;
}

/// <summary>
/// Where a launch has got to, for a caller that shows it. There is no phase for having finished:
/// the call returning is that.
/// </summary>
public enum LaunchPhase
{
    /// <summary>Started, and nothing under the watched folder is running yet.</summary>
    LookingForTheGame,

    /// <summary>A process was seen, and what follows lasts as long as the session does.</summary>
    Playing
}

public interface IProcessService
{
    /// <param name="watchFolder">
    /// Where the game's processes live, for <paramref name="waitForChildren"/>. Given explicitly
    /// because the thing being started is not always the game: launching through Steam starts
    /// Steam, and deriving the folder from that would watch Steam's own install directory.
    /// Falls back to the folder containing <paramref name="fileName"/> when null.
    /// </param>
    /// <param name="ct">
    /// Abandons the search for the game. Only the search: once the game has been seen, the wait for
    /// it to exit runs to the end, because whoever is waiting has a mount to take down and the game
    /// is on screen.
    /// </param>
    /// <param name="phase">
    /// Told when the search turns into a session. Without it a caller cannot tell the two apart:
    /// both are this one call not having returned yet, and one of them lasts as long as the game.
    /// </param>
    Task<ProcessRunResult> StartProcessAsync(string fileName, string arguments, bool runAsAdmin = false, bool waitForChildren = true, string? watchFolder = null, CancellationToken ct = default, IProgress<LaunchPhase>? phase = null);
    Task OpenFolderAsync(string folderPath);

    /// <summary>
    /// Opens a link in the user's browser. Not <c>Process.Start</c> with shell execute: that one
    /// opens nothing at all from inside a container, and says nothing about it.
    /// </summary>
    Task OpenUrlAsync(string url);
}
