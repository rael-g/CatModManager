using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Services;

/// <summary>
/// Says that what happens to a file of a mod is the application's own doing, so that unmounting
/// does not report it as written to by the game.
/// </summary>
public interface IOwnWrites
{
    /// <summary>
    /// Around one write, rename or deletion of the file at <paramref name="path"/>. Disposing
    /// records the deployed link to it as it is now.
    /// </summary>
    IDisposable? Writing(string path);
}

/// <summary>The links deployed now. Taken once for each operation that writes into a mod.</summary>
public sealed class DeployedFiles(IHardlinkStateStore store)
{
    public IOwnWrites? Begin()
    {
        var links = store.StartedMounts()
            .SelectMany(store.Load)
            .Where(entry => entry.Identity != null)
            .ToLookup(entry => entry.Identity!);

        return links.Count == 0 ? null : new Writes(store, links);
    }

    private sealed class Writes(IHardlinkStateStore store, ILookup<string, HardlinkStateEntry> links) : IOwnWrites
    {
        public IDisposable? Writing(string path) =>
            FileFacts.Identity(path) is { } identity && links.Contains(identity)
                ? new Restamp(store, links[identity])
                : null;
    }

    private sealed class Restamp(IHardlinkStateStore store, IEnumerable<HardlinkStateEntry> links) : IDisposable
    {
        public void Dispose()
        {
            foreach (var link in links)
                if (FileFacts.ChangedAtUtc(link.DestPath) is { } changed
                    && FileFacts.Identity(link.DestPath) == link.Identity)
                    store.Restamp(link.DestPath, changed);
        }
    }
}
