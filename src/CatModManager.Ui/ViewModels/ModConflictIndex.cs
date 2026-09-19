using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// Who overwrites whom, computed once and kept until CMM itself changes the answer.
///
/// Only CMM's own events can change it: reordering, enabling, installing, removing, and rescanning.
/// Editing a mod's files from outside changes what is in them, not which paths they claim nor in
/// what order — and when the folder structure really does change out there, Rescan is the trigger.
/// This is a view, never the source of truth; the mount reads the disk live every time, so a stale
/// index shows old information and cannot make CMM mount the wrong thing.
/// </summary>
public class ModConflictIndex
{
    private readonly IConflictResolver _resolver;
    private readonly Func<IEnumerable<Mod>> _mods;

    private Task<IReadOnlyList<ConflictReport>>? _report;

    public ModConflictIndex(IConflictResolver resolver, Func<IEnumerable<Mod>> mods)
    {
        _resolver = resolver;
        _mods     = mods;
    }

    /// <summary>Throws the answer away. The next reader pays for a new one.</summary>
    public void Invalidate() => _report = null;

    /// <summary>
    /// What disputes <paramref name="mod"/>'s files, empty when nothing does.
    ///
    /// The mod list is snapshotted here, on the caller's thread, and the scan runs off it — a list of
    /// hundreds of mods is a directory walk, and it cannot freeze the window on a drag.
    /// </summary>
    public async Task<IReadOnlyList<ModConflictInfo>> ForAsync(Mod mod)
    {
        if (_report == null)
        {
            var snapshot = _mods().ToList();
            _report = Task.Run(() => _resolver.GetConflictReport(snapshot));
        }

        var reports = await _report;
        return reports.FirstOrDefault(r => r.Mod == mod)?.Conflicts ?? [];
    }
}
