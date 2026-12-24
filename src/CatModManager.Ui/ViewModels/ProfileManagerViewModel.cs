using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// Owns all profile list / CRUD state and commands, for one game at a time.
///
/// Communicates with MainWindowViewModel via events and callbacks:
///   - ApplyProfile   → called when a profile is loaded; caller puts it on screen.
///   - ProfileLoaded  → awaited after that, for what has to read the disk.
///   - BuildSaveData  → callback that returns the current Profile to persist.
///   - IsVfsMounted   → callback used by DeleteProfile to guard against deletion while mounted.
///   - ConfirmDelete  → async callback set by the View to show a confirmation dialog.
///   - CurrentGameId  → which game new profiles belong to, and which ones the list shows.
/// </summary>
public partial class ProfileManagerViewModel : ViewModelBase
{
    private readonly IProfileService  _profileService;
    private readonly IConfigService   _configService;
    private readonly ILogService      _logService;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private int _suppressionCount;
    private ProfileSummary? _previousProfile;
    private bool _confirming;
    private OnScreen? _onScreen;
    private int _screensLeft;
    private Task _saves = Task.CompletedTask;

    private sealed record OnScreen(long ProfileId, long? GameId);


    /// <summary>
    /// Puts a loaded profile on screen. From here on, what is saved is saved under its id, so the
    /// list on screen has to be its own by the time this returns.
    /// </summary>
    public Action<Profile>?      ApplyProfile;

    /// <summary>
    /// Called after a profile is on screen, and awaited. Part of what follows reads the disk:
    /// leaving it unawaited would let a caller that awaited the load act on a list still being built.
    /// </summary>
    public Func<Profile, Task>? ProfileLoaded;

    /// <summary>Called when saving — returns the Profile snapshot to persist.</summary>
    public Func<Profile>?        BuildSaveData;

    /// <summary>Returns whether the VFS is currently mounted (guard for delete).</summary>
    public Func<bool>?           IsVfsMounted;

    /// <summary>
    /// The game whose profiles are listed, and that a new profile joins. Null means the parked
    /// ones — profiles with no game at all.
    /// </summary>
    public Func<long?>?          CurrentGameId;

    /// <summary>Set by the View to show a confirmation dialog before deleting a profile.</summary>
    public Func<string, Task<bool>>? ConfirmDelete;

    /// <summary>
    /// Called with the unsaved copy, to give it its own of whatever a profile does not share with
    /// the rest of the library. Runs before the copy is saved, so what it writes onto the copy is
    /// part of the insert.
    /// </summary>
    public Func<Profile, Task>? PrepareCopy;

    /// <summary>Told the id a duplicate was saved under.</summary>
    public Func<Profile, long, Task>? CopySaved;

    /// <summary>
    /// Called before the open profile's row is deleted, to take with it what belonged to it alone.
    /// Runs while its mod list is still on screen, which is where that is known.
    /// False stops the deletion, and the profile is loaded again as it was left.
    /// </summary>
    public Func<Task<bool>>? DiscardWhatIsOnlyMine;

    /// <summary>Called once a deletion is over, whether it went through or was stopped.</summary>
    public Func<Task>? DeletionEnded;

    /// <summary>
    /// Set by the View: asks for the new name, given the current one, and returns null if the user
    /// backed out. Renaming is reached from a menu entry, which has nowhere to type.
    /// </summary>
    public Func<string, Task<string?>>? RequestRename;

    /// <summary>
    /// Set by the View to confirm a profile switch. Receives the new profile name.
    /// Return false to cancel. Only invoked when CheckHasActiveDownloads (set by a plugin) returns true.
    /// </summary>
    public Func<string, Task<bool>>? ConfirmProfileChange;


    [ObservableProperty]
    private ProfileSummary? _currentProfile;

    [ObservableProperty]
    private string? _profileDisplayName;

    [ObservableProperty]
    private ObservableCollection<ProfileSummary> _availableProfiles = new();

    /// <summary>
    /// What the rest of the application still asks for. Plugins and the session state care about the
    /// name on screen, not which row it came from.
    /// </summary>
    public string? CurrentProfileName => CurrentProfile?.Name;


    /// <summary>The profile whose list is on screen, or null when the list is no profile's.</summary>
    public long? ShownProfileId => _onScreen?.ProfileId;

    public bool IsAutoSaveSuppressed => _suppressionCount > 0;

    public IDisposable SuppressAutoSave() => new Suppressor(this);

    private sealed class Suppressor : IDisposable
    {
        private readonly ProfileManagerViewModel _vm;
        public Suppressor(ProfileManagerViewModel vm) { _vm = vm; Interlocked.Increment(ref _vm._suppressionCount); }
        public void Dispose() => Interlocked.Decrement(ref _vm._suppressionCount);
    }


    public ProfileManagerViewModel(
        IProfileService profileService,
        IConfigService  configService,
        ILogService     logService)
    {
        _profileService = profileService;
        _configService  = configService;
        _logService     = logService;
    }


    partial void OnCurrentProfileChanged(ProfileSummary? value)
    {
        OnPropertyChanged(nameof(CurrentProfileName));

        if (IsAutoSaveSuppressed || _confirming) return;
        if (value != null && AvailableProfiles.Contains(value))
        {
            ProfileDisplayName = value.Name;
            _ = ConfirmAndLoadAsync(value);
        }
    }

    private async Task<bool> ConfirmAndLoadAsync(ProfileSummary profile)
    {
        if (ConfirmProfileChange != null)
        {
            bool ok = await ConfirmProfileChange(profile.Name);
            if (!ok)
            {
                _confirming = true;
                CurrentProfile     = _previousProfile;
                ProfileDisplayName = _previousProfile?.Name;
                _confirming = false;
                return false;
            }
        }
        _previousProfile = profile;
        await LoadProfileAsync(profile.Id);
        return true;
    }


    [RelayCommand]
    public async Task NewProfile()
    {
        long? gameId = CurrentGameId?.Invoke();
        string newName = GetUniqueProfileName("NewProfile");
        long id;

        await _lock.WaitAsync();
        try
        {
            id = await _profileService.SaveProfileAsync(new Profile { Name = newName, GameId = gameId });
        }
        catch (Exception ex) { _logService.LogError("Could not create the profile", ex); return; }
        finally { _lock.Release(); }

        await RefreshListAsync(id);
        await LoadProfileAsync(id);
    }

    /// <summary>
    /// Creates a profile holding what is on screen right now — the same mods, ticked the same way,
    /// in the same order.
    ///
    /// New Profile deliberately starts blank, and a mod installed since then reaches every profile
    /// of the game unticked, because enabling one behind the user's back changes how their game
    /// runs. Both are right, and both leave the same gap: trying a variation of a working setup
    /// meant re-ticking the list by hand, which for a few hundred mods is not something anyone
    /// does twice.
    ///
    /// A capture folder is the one thing not shared: two profiles pointing at the same one would be
    /// writing each other's kept files, so <see cref="PrepareCopy"/> gives the copy its own.
    ///
    /// Built from <see cref="BuildSaveData"/> rather than reread from the database, so unticking
    /// something and duplicating immediately copies what the user is looking at instead of the
    /// last state that happened to be written.
    /// </summary>
    [RelayCommand]
    public async Task DuplicateProfile()
    {
        if (CurrentProfile is not { } source) return;
        if (BuildSaveData?.Invoke() is not { } copy) return;

        // Id zero is what makes this an insert instead of an overwrite of the profile it came from.
        copy.Id     = 0;
        copy.Name   = GetUniqueProfileName($"{source.Name} copy");
        copy.GameId = CurrentGameId?.Invoke();

        if (PrepareCopy != null)
        {
            try { await PrepareCopy(copy); }
            catch (Exception ex) { _logService.LogError("Could not duplicate the profile", ex); return; }
        }

        long id;
        await _lock.WaitAsync();
        try
        {
            id = await _profileService.SaveProfileAsync(copy);
            if (CopySaved != null) await CopySaved(copy, id);
            _logService.Log($"Profile '{source.Name}' duplicated as '{copy.Name}'.");
        }
        catch (Exception ex) { _logService.LogError("Could not duplicate the profile", ex); return; }
        finally { _lock.Release(); }

        await RefreshListAsync(id);
        await LoadProfileAsync(id);
    }

    /// <summary>Opens a profile, once the user confirms if there is a reason to ask.</summary>
    /// <returns>False when no such profile is listed, or the user chose to stay.</returns>
    public async Task<bool> SwitchToAsync(long profileId)
    {
        if (CurrentProfile?.Id == profileId) return true;
        if (AvailableProfiles.FirstOrDefault(p => p.Id == profileId) is not { } profile) return false;

        _confirming = true;
        try { CurrentProfile = profile; }
        finally { _confirming = false; }

        ProfileDisplayName = profile.Name;
        return await ConfirmAndLoadAsync(profile);
    }

    [RelayCommand]
    public async Task DeleteProfile()
    {
        if (CurrentProfile is not { } profile) return;

        if (ConfirmDelete != null && !await ConfirmDelete(profile.Name)) return;

        if (IsVfsMounted?.Invoke() == true)
        {
            _logService.Log("ERROR: Cannot delete the active profile while it is mounted. Unmount first.");
            return;
        }

        await FinishSavesAsync();
        var shown = _onScreen;
        _onScreen = null;

        if (DiscardWhatIsOnlyMine != null)
        {
            bool discarded;
            using (SuppressAutoSave())
            {
                try { discarded = await DiscardWhatIsOnlyMine(); }
                catch (Exception ex)
                {
                    _logService.LogError("Could not delete the profile", ex);
                    _onScreen ??= shown;
                    return;
                }
            }

            if (!discarded)
            {
                await LoadProfileAsync(profile.Id);
                if (DeletionEnded != null) await DeletionEnded();
                return;
            }
        }

        await _lock.WaitAsync();
        try
        {
            using (SuppressAutoSave())
            {
                CurrentProfile     = null;
                ProfileDisplayName = null;

                await _profileService.DeleteProfileAsync(profile.Id);
                _logService.Log($"Profile '{profile.Name}' deleted.");

                AvailableProfiles.Remove(profile);
            }
        }
        catch (Exception ex)
        {
            _logService.LogError("Could not delete the profile", ex);
            _onScreen ??= shown;
            return;
        }
        finally { _lock.Release(); }

        await RefreshListAsync(null);
        if (AvailableProfiles.Count > 0) await LoadProfileAsync(AvailableProfiles[0].Id);
        else await NewProfile();

        if (DeletionEnded != null) await DeletionEnded();
    }

    [RelayCommand]
    public async Task RenameProfile()
    {
        if (CurrentProfile is not { } profile) return;

        string? asked = RequestRename != null
            ? await RequestRename.Invoke(profile.Name)
            : ProfileDisplayName;
        if (string.IsNullOrWhiteSpace(asked) || asked == profile.Name) return;

        await _lock.WaitAsync();
        try
        {
            string newName = asked;

            await _profileService.RenameProfileAsync(profile.Id, newName);

            _logService.Log($"Profile renamed: '{profile.Name}' → '{newName}'");
            await RefreshListAsync(profile.Id);
        }
        catch (Exception ex) { _logService.LogError("Could not rename the profile", ex); }
        finally { _lock.Release(); }
    }

    /// <summary>
    /// Saves what is on screen into the profile it belongs to. Both are taken now, so the write can
    /// run however late. With no profile on screen there is nothing to take.
    /// </summary>
    /// <returns>Done when this save and every one asked before it have been written.</returns>
    [RelayCommand]
    public Task SaveProfile()
    {
        if (_onScreen is not { } shown) return _saves;

        Profile profile;
        try { profile = BuildSaveData?.Invoke() ?? new Profile(); }
        catch (Exception ex)
        {
            _logService.LogError("Could not save the profile", ex);
            return _saves;
        }

        profile.Id     = shown.ProfileId;
        profile.GameId = shown.GameId;
        return _saves = WriteAfterAsync(_saves, profile);
    }

    /// <summary>
    /// Says the list on screen is about to stop being any profile's, as when the game changes under
    /// it. Nothing is saved from here until a profile is loaded.
    /// </summary>
    /// <returns>Done when the saves already asked for have been written.</returns>
    public Task LeaveScreen()
    {
        _screensLeft++;
        _onScreen = null;
        return _saves;
    }

    /// <returns>Done when nothing asked to be saved is still waiting.</returns>
    public async Task FinishSavesAsync()
    {
        Task asked;
        do
        {
            asked = _saves;
            await asked;
        }
        while (asked != _saves);
    }


    public void AutoSave()
    {
        if (IsAutoSaveSuppressed) return;
        _ = SaveProfile();
    }

    public async Task RefreshListAsync(long? selectId = null)
    {
        var profiles = await _profileService.ListProfilesAsync(CurrentGameId?.Invoke());

        using (SuppressAutoSave())
        {
            var keep = selectId ?? CurrentProfile?.Id;

            AvailableProfiles.Clear();
            foreach (var p in profiles) AvailableProfiles.Add(p);

            CurrentProfile     = AvailableProfiles.FirstOrDefault(p => p.Id == keep);
            ProfileDisplayName = CurrentProfile?.Name;
            _previousProfile   = CurrentProfile;
        }
    }

    /// <summary>Re-reads the profile that is open, discarding what is in the UI for it.</summary>
    public Task ReloadCurrentAsync()
        => CurrentProfile is { } p ? LoadProfileAsync(p.Id) : Task.CompletedTask;

    /// <summary>
    /// Opens the profiles of a game the user just switched to: the one asked for, else the first,
    /// and a fresh one when the game has none — a game with no profile at all is not something the
    /// user can do anything with.
    ///
    /// With no game selected, nothing is created. That is a fresh installation, where the answer is
    /// "add a game", not a profile parked over no folder that the user then has to notice and
    /// delete.
    /// </summary>
    public async Task OpenGameProfilesAsync(long? preferredProfileId)
    {
        await RefreshListAsync(preferredProfileId);

        if (CurrentProfile is { } profile) await LoadProfileAsync(profile.Id);
        else if (AvailableProfiles.Count > 0) await LoadProfileAsync(AvailableProfiles[0].Id);
        else if (CurrentGameId?.Invoke() != null) await NewProfile();
    }


    public async Task LoadProfileAsync(long profileId)
    {
        int screensLeft = _screensLeft;
        await FinishSavesAsync();
        await _lock.WaitAsync();

        var previous = _onScreen;
        _onScreen = null;
        try
        {
            var p = await _profileService.LoadProfileAsync(profileId);

            // Whoever left the screen meanwhile loads what belongs on it now.
            if (screensLeft != _screensLeft) return;

            if (p == null)
            {
                _logService.Log($"LOAD ERROR: Profile not found: {profileId}");
                _onScreen = previous;
                return;
            }
            previous = null;

            using (SuppressAutoSave())
            {
                var summary = AvailableProfiles.FirstOrDefault(s => s.Id == profileId)
                              ?? new ProfileSummary(profileId, p.Name);
                CurrentProfile     = summary;
                ProfileDisplayName = p.Name;
                _previousProfile   = summary;
                _configService.Current.LastProfileId = profileId;
                _configService.Save();
            }

            ApplyProfile?.Invoke(p);
            _onScreen = new OnScreen(profileId, p.GameId);

            if (ProfileLoaded != null) await ProfileLoaded(p);
            _logService.Log($"Profile '{p.Name}' loaded.");
        }
        catch (Exception ex)
        {
            _logService.LogError("Could not load the profile", ex);
            if (screensLeft == _screensLeft) _onScreen ??= previous;
        }
        finally { _lock.Release(); }
    }

    private async Task WriteAfterAsync(Task earlier, Profile profile)
    {
        await earlier;
        await _lock.WaitAsync();
        try
        {
            var stored = (await _profileService.ListAllProfilesAsync()).FirstOrDefault(p => p.Id == profile.Id);
            if (stored == null) return;

            // The name is the stored one: a rename made while this waited stands.
            profile.Name = stored.Name;
            await _profileService.SaveProfileAsync(profile);

            if (_onScreen?.ProfileId != profile.Id) return;
            using (SuppressAutoSave())
            {
                _configService.Current.LastProfileId = profile.Id;
                _configService.Save();
            }
        }
        catch (Exception ex) { _logService.LogError("Could not save the profile", ex); }
        finally { _lock.Release(); }
    }

    private string GetUniqueProfileName(string baseName)
    {
        string name = baseName;
        int counter = 1;
        while (AvailableProfiles.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"{baseName} {counter++}";
        return name;
    }
}
