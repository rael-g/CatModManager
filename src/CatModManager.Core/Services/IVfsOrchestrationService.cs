using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>The capture folder of one mount point, and which mount point it belongs to.</summary>
public readonly record struct CaptureTarget(string Root, string MountPointId);

public interface IVfsOrchestrationService
{
    bool IsMounted { get; }

    /// <summary>
    /// The folder <paramref name="owner"/> captures into at a mount point: the one it already has,
    /// else one no other profile of the game holds. With <paramref name="unused"/>, one that is not
    /// on disk either.
    /// </summary>
    Task<string> CaptureFolderForAsync(string modsFolder, MountOwner owner, string mountPointId, bool unused = false) =>
        Task.FromResult(OverwriteFolder.PathFor(modsFolder, owner.ProfileName, mountPointId));

    /// <summary>
    /// One entry per mount standing right now, each naming its owner.
    ///
    /// An entry is null when that mount was left by a version that did not record an owner. A mount
    /// that cannot answer for itself is not one that answers "nobody", which is why it is an entry
    /// rather than an absence.
    ///
    /// More than one is possible: two games are two folders and share nothing. Whether it is allowed
    /// is a rule kept above this.
    /// </summary>
    IReadOnlyList<MountOwner?> MountedOwners { get; }

    /// <summary>
    /// What the last unmount left in the game folder that nobody has ruled on, per mount point.
    /// Whatever had an answer was already carried out and is not here.
    ///
    /// Empty in a settled setup, which is the state the whole feature exists to reach.
    /// </summary>
    IReadOnlyList<MountAftermath> PendingReview { get; }

    /// <summary>
    /// Applies the memory to <see cref="PendingReview"/> again, for after the user has answered.
    /// What still has no answer stays pending.
    /// </summary>
    /// <param name="gameId">
    /// Whose decisions rule a mount that recorded no game. Any other is ruled by its own.
    /// </param>
    /// <param name="captureRoots">
    /// Where captures out of each mount point go, by resolved mount point path, for a mount that
    /// recorded no capture folder of its own, or whose profile no longer exists. Any other keeps
    /// what it recorded, whatever is supplied.
    /// </param>
    /// <returns>
    /// How many files were moved into a capture folder. A capture folder holding its first file is
    /// a mod that did not exist a moment ago, and the list on screen has no other way to learn that.
    /// </returns>
    Task<int> ApplyPendingAsync(long gameId, IReadOnlyDictionary<string, CaptureTarget>? captureRoots = null);

    /// <summary>
    /// How many files the unmount itself moved into a capture folder, by answers given before this
    /// session. Counted apart from <see cref="ApplyPendingAsync"/> because nothing is asked for
    /// these — a settled setup captures every file without a question, and the list on screen has
    /// to learn about the folder all the same.
    /// </summary>
    int CapturedWhileUnmounting { get; }

    /// <summary>
    /// How many files of <see cref="PendingReview"/> were to be captured and could not be, so they are
    /// still in the game folder. Current as of the last unmount or <see cref="ApplyPendingAsync"/>.
    /// </summary>
    int NotCaptured { get; }

    /// <summary>
    /// Paths, relative to their mount point, written through the link during the session that just
    /// came down. The deployed file is the mod's own file, so the mod now carries an edit it did not
    /// ship, in every profile that uses it.
    ///
    /// Told, not acted on, and no promise is broken by it: what CMM undertakes is to give the game
    /// folder back, not to keep a mod's files as they were downloaded. It is here so the one mod
    /// worth reinstalling can be named. Only where the platform can see it — Linux, via ctime.
    /// </summary>
    IReadOnlyList<string> EditedInPlace { get; }

    /// <summary>
    /// Says which game and profile are on screen. A capture into the folder of any other one is
    /// added to that profile's saved list as it happens; the one on screen is left to whoever holds
    /// its list. Unset means nothing is on screen.
    /// </summary>
    Func<MountOwner>? OpenProfile { set; }

    Task<OperationResult> MountAsync(MountOptions options);
    /// <param name="only">
    /// Which mount to take down, or null for all of them. A mount point whose owner is not known
    /// answers only to null.
    /// </param>
    Task<OperationResult> UnmountAsync(MountOwner? only = null);
    /// <summary>
    /// Takes charge of whatever was still mounted when the app opened, without touching it.
    ///
    /// A mount is state of the system rather than of the process: a session that ended — closed,
    /// killed, or cut off at the wall — leaves its links in the game folder, and the next session
    /// carries on with them as though it had just mounted. Unmount is what takes them out.
    /// </summary>
    /// <returns>The mount points that were found standing.</returns>
    IReadOnlyList<string> AdoptExistingMounts();
}
