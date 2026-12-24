using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Imports;

/// <summary>How an installer would install a package.</summary>
public sealed record PlannedInstall(IReadOnlyList<FileMove> Moves, InstallerChoices? Choices);

/// <summary>What an import needs from the application around it.</summary>
public interface IImportHost
{
    /// <summary>
    /// Changes the list of a profile and saves it, whether or not the profile is open. A profile that
    /// is gone is left so.
    /// </summary>
    Task EditProfileAsync(long profileId, Action<List<Mod>> edit);

    /// <summary>Has an installer say what to copy from a package that has no recorded result.</summary>
    /// <param name="choices">Applied first; only what they do not settle is asked.</param>
    /// <returns>Null when the user has to be asked and may not be, or gave up.</returns>
    Task<PlannedInstall?> PlanAsync(long gameId, string package, InstallerChoices? choices, bool mayAsk);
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
