using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Imports;
using CatModManager.Core.Models;

namespace CatModManager.Ui.ViewModels;

/// <summary>How the window of an import was left.</summary>
public enum ImportOutcome
{
    Closed,
    Imported,
    NotARecipe,

    /// <summary>The user would rather have the file installed as any mod.</summary>
    AsMod,
}

public partial class MainWindowViewModel
{
    /// <summary>
    /// Shows what importing the file would do, and imports it if the user says so. Wired by the host.
    /// </summary>
    public Func<string, bool, Task<ImportOutcome>>? OpenImport { get; set; }

    internal async Task EditProfileAsync(long gameId, long profileId, Func<List<Mod>, Mod> edit)
    {
        await InitialLoadTask;
        if (ProfileManager.ShownProfileId == profileId)
        {
            EditTheShownList(edit);
            return;
        }

        Mod? placed = null;
        await ProfileManager.AfterSaves(() =>
            StoredProfiles.EditAsync(_profileService, profileId, mods => placed = edit(mods)));

        if (CurrentGameId != gameId || placed == null
            || Library.AllMods.Any(m => string.Equals(
                m.ModRootPath, placed.ModRootPath, StringComparison.OrdinalIgnoreCase))) return;

        var mine = new Mod(placed.Name, placed.ModRootPath, 0, version: placed.Version) { IsEnabled = false };
        mine.SetGroups(placed.Group, placed.Groups.Skip(1));
        Library.InsertNewMod(mine);
    }

    private void EditTheShownList(Func<List<Mod>, Mod> edit)
    {
        var mods = Library.AllMods.ToList();
        using (Library.HoldSaves())
        {
            edit(mods);
            for (var i = 0; i < mods.Count; i++)
            {
                var at = Library.AllMods.IndexOf(mods[i]);
                if (at < 0) Library.AllMods.Insert(i, mods[i]);
                else if (at != i) Library.AllMods.Move(at, i);
            }
            Library.UpdatePriorities();
        }

        RefreshModMountPointDisplayNames();
        Library.NotifyChanged();
    }

    internal async Task AddMountPointsAsync(long gameId, IReadOnlyList<MountPointDef> mountPoints)
    {
        await InitialLoadTask;
        if (CurrentGameId == gameId)
        {
            GameConfig.AddMountPoints(mountPoints);
            await GameManager.SaveCurrentGameAsync();
            return;
        }

        if (await _gameService.LoadGameAsync(gameId) is not { } game) return;

        game.UserMountPoints.AddRange(mountPoints);
        await _gameService.SaveGameAsync(game);
    }

    internal async Task RemoveMountPointsAsync(long gameId, IReadOnlyList<string> ids)
    {
        await InitialLoadTask;
        if (CurrentGameId == gameId)
        {
            // A mod put there on screen may not be saved yet. Rows of folders already deleted do not count.
            var shown = Library.AllMods.Where(m => Directory.Exists(m.ModRootPath))
                .Select(m => m.MountPointId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            GameConfig.RemoveMountPoints(ids.Where(id => !shown.Contains(id)).ToList());
            await GameManager.SaveCurrentGameAsync();
            return;
        }

        if (await _gameService.LoadGameAsync(gameId) is not { } game) return;

        game.UserMountPoints.RemoveAll(mp => ids.Contains(mp.Id));
        await _gameService.SaveGameAsync(game);
    }

    internal async Task<PlannedInstall?> PlanInstallAsync(PlanRequest request)
    {
        await InitialLoadTask;
        if (await _gameService.LoadGameAsync(request.GameId) is not { } game) return null;

        var support = _gameSupports.GetSupportById(game.GameSupportId);
        return await Installer.PlanAsync(request,
            MountPointDef.Effective(support.GameDefinedMountPoints, game.UserMountPoints), game.ModsFolderPath);
    }

    public void LogImportFailure(string message, Exception failure) => _logService.LogError(message, failure);

    /// <summary>Takes in the profile an import made, and opens it.</summary>
    public async Task ShowImportedAsync(long profileId)
    {
        await ProfileManager.RefreshListAsync(ProfileManager.ShownProfileId);
        await ProfileManager.SwitchToAsync(profileId);
    }
}
