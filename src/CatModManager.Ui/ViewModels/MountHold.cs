using System.Collections.Generic;
using CatModManager.Core.Models;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// A launch's claim on the mount, given back when it ends.
///
/// Carries a token rather than being a bare count so that a hold can be given back only while it is
/// still outstanding: Unmount forgets every holder, and a launch still unwinding from the mount that
/// came down would otherwise spend the hold of the launch that replaced it.
/// </summary>
public readonly record struct MountHold(bool IsSuccess, long Token, string? ErrorMessage)
{
    /// <summary>What the mount this launch made could not do; null when it made none.</summary>
    public IReadOnlyList<string>? Warnings { get; init; }

    public static MountHold Taken(long token) => new(true, token, null);

    public static MountHold Failed(OperationResult result) => new(false, 0, result.ErrorMessage);

    /// <summary>A hold that was never taken. Giving it back does nothing.</summary>
    public static MountHold None => new(false, -1, null);
}
