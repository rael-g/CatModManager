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
    /// Every mount point with a recorded start that was never cleared — the folders a session that
    /// never unmounted left behind.
    ///
    /// Recovery needs the names, not only the links. Taking the links out is done from the entries,
    /// which carry their own destinations; working out what the dead session <em>left</em> in a game
    /// folder needs a folder to walk and an instant to compare against, and both belong to a mount
    /// point rather than to any one entry.
    /// </summary>
    IReadOnlyList<string> StartedMounts();
}

/// <param name="Identity">
/// Which file was actually deployed, per <see cref="FileFacts.Identity"/>. Null when it could not be
/// determined, or when the row predates the column — unmount then falls back to trusting the path.
/// </param>
public record HardlinkStateEntry(string RelPath, string DestPath, string? BackupPath, string? Identity = null);
