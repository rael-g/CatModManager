using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

public interface IModManagementService
{
    /// <param name="copied">Receives the moves whose source was there, in the order they were copied.</param>
    Task<string> InstallModFromMappingAsync(
        string archivePath,
        string modName,
        string targetBaseDir,
        FileMapping fileMapping,
        string? overrideTargetPath = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default,
        ICollection<FileMove>? copied = null, bool keepSpelling = false);
}
