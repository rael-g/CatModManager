using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Tests.Support;

/// <summary>A profile service whose writes and reads wait while a test holds them.</summary>
public sealed class GatedProfileService(IProfileService inner) : IProfileService
{
    private TaskCompletionSource? _saves;
    private TaskCompletionSource? _loads;

    public void HoldSaves() => _saves = new TaskCompletionSource();
    public void HoldLoads() => _loads = new TaskCompletionSource();
    public void ReleaseSaves() { var held = _saves; _saves = null; held?.SetResult(); }
    public void ReleaseLoads() { var held = _loads; _loads = null; held?.SetResult(); }

    public async Task<long> SaveProfileAsync(Profile profile)
    {
        if (_saves is { } held) await held.Task;
        return await inner.SaveProfileAsync(profile);
    }

    public async Task<Profile?> LoadProfileAsync(long profileId)
    {
        if (_loads is { } held) await held.Task;
        return await inner.LoadProfileAsync(profileId);
    }

    public Task<IReadOnlyList<ProfileSummary>> ListProfilesAsync(long? gameId) => inner.ListProfilesAsync(gameId);
    public Task<IReadOnlyList<ProfileSummary>> ListAllProfilesAsync() => inner.ListAllProfilesAsync();
    public Task DeleteProfileAsync(long profileId) => inner.DeleteProfileAsync(profileId);
    public Task RenameProfileAsync(long profileId, string newName) => inner.RenameProfileAsync(profileId, newName);
    public Task AddCaptureFolderAsync(long profileId, string folderPath, string mountPointId, bool enabled = true) =>
        inner.AddCaptureFolderAsync(profileId, folderPath, mountPointId, enabled);
    public Task ForgetGoneModsAsync(long gameId, long profileId, IReadOnlyCollection<string> modRootPaths) =>
        inner.ForgetGoneModsAsync(gameId, profileId, modRootPaths);
    public Task UninstallModAsync(long gameId, string modRootPath) => inner.UninstallModAsync(gameId, modRootPath);
}
