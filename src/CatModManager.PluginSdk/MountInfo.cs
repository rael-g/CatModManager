using System.Collections.Generic;

namespace CatModManager.PluginSdk;

/// <summary>Snapshot of VFS mount parameters, passed to IVfsLifecycleHook.</summary>
public sealed class MountInfo
{
    private readonly List<string> _warnings = [];

    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>
    /// Says what a hook could not do, in a sentence for the user. The mount goes on, and CMM logs it
    /// and keeps it in the status of the mount.
    /// </summary>
    public void Warn(string warning) => _warnings.Add(warning);

    public string? GameFolderPath { get; init; }

    /// <summary>The profile being mounted, or zero when the mount is for none.</summary>
    public long ProfileId { get; init; }
    public IReadOnlyList<IModInfo> ActiveMods { get; init; } = [];

    /// <summary>
    /// The game definition in force, or null when the game is being managed generically. It says
    /// what the user configured, which is not the same as what the folder contains — a hook that
    /// needs to know the engine still has to look.
    /// </summary>
    public string? GameId { get; init; }

    /// <summary>
    /// The executable the user named for this game, or null when they named none.
    ///
    /// Carried because it is not derivable from <see cref="GameFolderPath"/> and it is often the
    /// only thing that names the title: a folder holds the engine's files, while the executable is
    /// what distinguishes two games built on it. It may also be a launcher or a wrapper script
    /// rather than the game.
    /// </summary>
    public string? GameExecutablePath { get; init; }
}

