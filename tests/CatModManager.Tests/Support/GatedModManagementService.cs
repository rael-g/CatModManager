using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Support;

/// <summary>Installs that wait while a test holds them, and go on to finish even if cancelled.</summary>
public sealed class GatedModManagementService(IModManagementService inner) : IModManagementService
{
    private readonly TaskCompletionSource _held = new();
    private readonly TaskCompletionSource _reached = new();

    /// <summary>Done once an install is waiting.</summary>
    public Task Reached => _reached.Task;

    public void Release() => _held.TrySetResult();

    public async Task<string> InstallModFromMappingAsync(
        string archivePath, string modName, string targetBaseDir, FileMapping fileMapping,
        string? overrideTargetPath = null, IProgress<double>? progress = null, CancellationToken ct = default,
        ICollection<FileMove>? copied = null, bool keepSpelling = false)
    {
        _reached.TrySetResult();
        await _held.Task;
        return await inner.InstallModFromMappingAsync(
            archivePath, modName, targetBaseDir, fileMapping, overrideTargetPath, progress, CancellationToken.None, copied);
    }
}
