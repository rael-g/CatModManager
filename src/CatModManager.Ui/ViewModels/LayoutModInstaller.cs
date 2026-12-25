using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// The installer for an archive no plugin claims: the user picks the mod roots in the layout
/// dialog, and each root, or their merge, becomes a part. Without a dialog the whole archive is
/// one mod.
/// </summary>
/// <param name="entries">Lists the archive. What it throws reaches the caller.</param>
internal sealed class LayoutModInstaller(
    Func<InstallLayoutRequest, Task<InstallLayoutChoice?>>? askLayout,
    Func<string, IReadOnlyList<string>> entries,
    IReadOnlyList<MountPointDef> mountPoints,
    string? mountPointId,
    string suggestedName) : IModInstaller
{
    public string Name => "layout";
    public int Priority => int.MinValue;
    public bool HeedsMayAsk => true;
    public bool CanInstall(string archivePath) => true;

    public async Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx)
    {
        var files = entries(archivePath);
        if (files.Count == 0)
            return InstallResult.Failure("it has nothing in it — nothing to install.");

        if (askLayout == null)
            return InstallResult.Success(ArchiveLayout.MappingForRoot("", files));

        if (!ctx.MayAsk) return InstallResult.HasToAsk();

        var answer = await askLayout(new InstallLayoutRequest(
            archivePath, files, mountPoints, mountPointId, suggestedName));

        if (answer == null || answer.Roots.Count == 0) return InstallResult.Cancelled();

        if (answer.Merge && answer.Roots.Count > 1)
        {
            var merged = new FileMapping();
            foreach (var root in answer.Roots)
                merged.AddRange(ArchiveLayout.MappingForRoot(root.Path, files));

            return InstallResult.Success([new InstalledPart(answer.Primary.Name, merged, answer.Primary.MountPointId)]);
        }

        return InstallResult.Success(answer.Roots
            .Select(r => new InstalledPart(r.Name, ArchiveLayout.MappingForRoot(r.Path, files), r.MountPointId))
            .ToList());
    }
}
