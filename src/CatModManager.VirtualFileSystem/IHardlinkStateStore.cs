using System;
using System.Collections.Generic;

namespace CatModManager.VirtualFileSystem;

/// <summary>
/// Persists the set of hard links created during a mount so they can be
/// reversed on unmount or after a crash.
/// </summary>
public interface IHardlinkStateStore
{
    void Save(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries);

    /// <param name="mountPoint">null = load all entries (crash recovery).</param>
    IReadOnlyList<HardlinkStateEntry> Load(string? mountPoint);

    /// <summary>
    /// Makes <paramref name="entries"/> all that is deployed at <paramref name="mountPoint"/>, and
    /// keeps everything else recorded about the mount.
    /// </summary>
    void Replace(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries);

    /// <summary>Takes each deployed file, by its path, as it stood at the time given. All or none.</summary>
    void Restamp(IReadOnlyDictionary<string, DateTime> changedAtByDestPath);

    /// <summary>Forgets the mount along with its entries.</summary>
    /// <param name="mountPoint">null = delete all entries.</param>
    void Clear(string? mountPoint);

    /// <summary>
    /// Records when a mount began. Persisted rather than held in memory because the session that
    /// needs to know is not always the session that started it — a crash ends the mount without
    /// ending it properly, and the next launch is what has to make sense of the game folder.
    /// </summary>
    void BeginMount(string mountPoint, DateTime startedAtUtc);

    /// <summary>When the mount at <paramref name="mountPoint"/> began, or null if nothing recorded it.</summary>
    DateTime? MountStart(string mountPoint);

    /// <summary>
    /// The files <paramref name="mountPoint"/> held before anything was deployed into it, relative to
    /// it. Call once the mount has begun: a mount that was never begun keeps nothing, and beginning
    /// it again forgets them.
    /// </summary>
    void RecordExistingFiles(string mountPoint, IReadOnlyList<string> names);

    /// <inheritdoc cref="RecordExistingFiles"/>
    /// <returns>Null when nothing was recorded, which is not the same as a folder that was empty.</returns>
    IReadOnlyList<string>? ExistingFiles(string mountPoint);

    /// <summary>
    /// Which game and profile the mount at <paramref name="mountPoint"/> was deployed for.
    ///
    /// Recorded apart from <see cref="BeginMount"/> because the driver that begins a mount knows
    /// the folder it is deploying into and nothing about games — the same reason
    /// <see cref="RecordWorkingFolders"/> is written by the caller.
    /// </summary>
    void RecordOwner(string mountPoint, MountOwner owner);

    /// <summary>
    /// Whose the mount at <paramref name="mountPoint"/> is, or null when nothing says — a mount
    /// left by a version that did not record it. Unknown is not "nobody's": it is a mount that
    /// cannot answer for itself, and the user is the one who can.
    /// </summary>
    MountOwner? OwnerOf(string mountPoint);

    /// <summary>
    /// Every mount point with a recorded start that was never cleared — the folders a session that
    /// never unmounted left behind.
    ///
    /// Recovery needs the names, not only the links. Taking the links out is done from the entries,
    /// which carry their own destinations; working out what the dead session <em>left</em> in a game
    /// folder needs a folder to walk and an instant to compare against, and both belong to a mount
    /// point rather than to any one entry.
    /// </summary>
    IReadOnlyList<string> StartedMounts();

    /// <summary>
    /// What was found in <paramref name="mountPoint"/> and still has no answer, carried across
    /// sessions.
    ///
    /// A survey that only reports what arrived since the mount began asks about a file exactly once:
    /// leave the row blank, close the app, and by the next mount the file is older than the window
    /// and is never mentioned again — silently treated as a file of the game.
    ///
    /// Kept as the files themselves rather than as a mark on the clock. A time range wide enough to
    /// cover an unanswered file also covers every minute CMM was not running, and a platform update
    /// in that gap would come back as the whole game having appeared. What a session did not answer
    /// is a set that a session built; nothing enters it while nothing is mounted.
    /// </summary>
    void SaveUnanswered(string mountPoint, IReadOnlyList<AppearedFile> files);

    /// <inheritdoc cref="SaveUnanswered"/>
    IReadOnlyList<AppearedFile> Unanswered(string mountPoint);

    /// <summary>
    /// Folders inside <paramref name="mountPoint"/> that belong to CMM rather than to the game —
    /// where the mods and downloads are kept.
    ///
    /// They default to living inside the game folder, so a survey that does not know about them
    /// offers the entire mod library as files somebody left behind. Persisted because the session
    /// that has to know is not always the session that mounted: crash recovery runs before any game
    /// is open, with nothing in hand to say which folders were ours.
    /// </summary>
    void RecordWorkingFolders(string mountPoint, IReadOnlyList<string> folders);

    /// <inheritdoc cref="RecordWorkingFolders"/>
    IReadOnlyList<string> WorkingFolders(string mountPoint);

    /// <summary>
    /// Where files captured out of <paramref name="mountPoint"/> go, and which mount point they came
    /// from.
    ///
    /// Written at mount time because that is where the mods folder, the profile name and the mount
    /// point id are all in hand. A session that adopts a mount has none of the three, and a file it
    /// finds already answered with Capture would arrive with nowhere to be put.
    /// </summary>
    void RecordCaptureTarget(string mountPoint, string root, string mountPointId);

    /// <inheritdoc cref="RecordCaptureTarget"/>
    /// <returns>Null when nothing recorded one, which is a mount made before this was kept.</returns>
    (string Root, string MountPointId)? CaptureTargetOf(string mountPoint);
}

/// <summary>
/// The game and profile a mount was deployed for. The id is which profile it is; the name is what
/// the question about the mount shows, and it keeps saying what it said when the mount was made.
/// </summary>
/// <param name="ProfileId">Zero when none was recorded.</param>
public readonly record struct MountOwner(long GameId, string ProfileName, long ProfileId = 0)
{
    /// <summary>
    /// Whether both are one profile: by id, or by name when either has no id. Not the record's
    /// equality, which compares every field.
    /// </summary>
    public bool Matches(MountOwner other) =>
        GameId == other.GameId
        && (ProfileId != 0 && other.ProfileId != 0 ? ProfileId == other.ProfileId : ProfileName == other.ProfileName);
}

/// <param name="Identity">
/// Which file was actually deployed, per <see cref="FileFacts.Identity"/>. Null when it could not be
/// determined, or when the row predates the column — unmount then falls back to trusting the path.
/// </param>
/// <param name="ChangedAt">
/// When that file last changed, per <see cref="FileFacts.ChangedAtUtc"/>, read once the mount had
/// deployed everything. The
/// identity survives a write that truncates the file in place; this does not. Null is "cannot tell",
/// and nothing is concluded from it.
/// </param>
public record HardlinkStateEntry(
    string RelPath, string DestPath, string? BackupPath, string? Identity = null, DateTime? ChangedAt = null);
