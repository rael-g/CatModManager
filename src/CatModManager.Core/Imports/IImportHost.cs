using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Imports;

/// <summary>How an installer would install a package.</summary>
public sealed record PlannedInstall(IReadOnlyList<FileMove> Moves, InstallerChoices? Choices)
{
    /// <summary>What was left out, or anything else the user is to be told, or null.</summary>
    public string? Note { get; init; }
}

/// <summary>A package of a mod of an import that needs an installer.</summary>
public sealed record PlanRequest(long GameId, string Package, string ModName)
{
    public string? MountPointId { get; init; }

    /// <summary>Applied first; only what they do not settle is asked.</summary>
    public InstallerChoices? Choices { get; init; }

    public bool MayAsk { get; init; }
}

/// <summary>What an import needs from the application around it.</summary>
public interface IImportHost
{
    /// <summary>
    /// Changes the list of a profile and saves it, whether or not the profile is open. A profile that
    /// is gone is left so.
    /// </summary>
    /// <param name="edit">Returns the mod it placed, which the open profile of the game lists too.</param>
    Task EditProfileAsync(long gameId, long profileId, Func<List<Mod>, Mod> edit);

    /// <summary>Gives the game mount points, whether or not it is open.</summary>
    Task AddMountPointsAsync(long gameId, IReadOnlyList<MountPointDef> mountPoints);

    /// <summary>
    /// Takes mount points from the game, whether or not it is open. One that a mod on screen is at stays.
    /// </summary>
    Task RemoveMountPointsAsync(long gameId, IReadOnlyList<string> ids);

    /// <summary>Has an installer say what to copy from a package that has no recorded result.</summary>
    /// <returns>Null when the user has to be asked and may not be, or gave up.</returns>
    Task<PlannedInstall?> PlanAsync(PlanRequest request);
}

public static class StoredProfiles
{
    /// <summary>Changes the list of a profile that is not open.</summary>
    public static async Task EditAsync(IProfileService profiles, long profileId, Action<List<Mod>> edit)
    {
        if (await profiles.LoadProfileAsync(profileId) is not { } profile) return;

        edit(profile.Mods);
        for (var i = 0; i < profile.Mods.Count; i++) profile.Mods[i].Priority = profile.Mods.Count - 1 - i;
        await profiles.SaveProfileAsync(profile);
    }
}
