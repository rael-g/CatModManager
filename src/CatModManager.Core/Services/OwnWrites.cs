using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>
/// Says that what happens to a file of a mod is the application's own doing, so that unmounting
/// does not report it as written to by the game. Disposing it, when the operation ends, records them all.
/// </summary>
public interface IOwnWrites : IDisposable
{
    /// <summary>
    /// Around one write, rename or deletion of the file at <paramref name="path"/>. Disposing
    /// takes note of the deployed link to it as it is now.
    /// </summary>
    IDisposable? Writing(string path);
}

/// <summary>The links deployed now. Taken once for each operation that writes into a mod.</summary>
public sealed class DeployedFiles(IHardlinkStateStore store, ILogService log)
{
    public IOwnWrites? Begin()
    {
        var links = store.StartedMounts()
            .SelectMany(store.Load)
            .Where(entry => entry.Identity != null)
            .ToLookup(entry => entry.Identity!);

        return links.Count == 0 ? null : new Writes(store, links, log);
    }

    private sealed class Writes(
        IHardlinkStateStore store, ILookup<string, HardlinkStateEntry> links, ILogService log) : IOwnWrites
    {
        private readonly Dictionary<string, DateTime> _changed = [];

        public IDisposable? Writing(string path) =>
            FileFacts.Identity(path) is { } identity && links.Contains(identity)
                ? new Restamp(_changed, links[identity])
                : null;

        public void Dispose()
        {
            if (_changed.Count == 0) return;

            // The files are already written, and all this costs is a report at the unmount.
            try { store.Restamp(_changed); }
            catch (Exception ex) { log.LogError("Could not record what was written while mounted", ex); }
        }
    }

    private sealed class Restamp(Dictionary<string, DateTime> changedAt, IEnumerable<HardlinkStateEntry> links) : IDisposable
    {
        public void Dispose()
        {
            foreach (var link in links)
                if (FileFacts.ChangedAtUtc(link.DestPath) is { } changed
                    && FileFacts.Identity(link.DestPath) == link.Identity)
                    changedAt[link.DestPath] = changed;
        }
    }
}
