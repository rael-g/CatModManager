using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.PluginSdk;

/// <summary>What a mod of a recipe takes on the other side, from the best to the worst.</summary>
public enum ExportState
{
    /// <summary>Downloads and installs by itself.</summary>
    Complete,

    /// <summary>The user points at the file, the hash confirms it, and it installs by itself.</summary>
    NoOrigin,

    /// <summary>Downloads by itself, and the user answers the installer.</summary>
    NoResult,

    /// <summary>Name and version, for the user to look for.</summary>
    Neither,
}

/// <summary>How a mod folder differs from what its installs left, by path with '/'.</summary>
public sealed record FileChanges(
    IReadOnlyList<string> Added, IReadOnlyList<string> Missing, IReadOnlyList<string> Modified)
{
    public bool Any => Added.Count + Missing.Count + Modified.Count > 0;
}

/// <summary>An enabled mod as a recipe would hold it.</summary>
/// <param name="Changes">What was changed by hand, or null when it cannot be told.</param>
public sealed record ExportedMod(string Name, string Version, ExportState State, FileChanges? Changes);

/// <summary>A folder of overrides that may go with a recipe.</summary>
/// <param name="Id">Names it to <see cref="IExportDraft.SaveAsync"/>.</param>
/// <param name="Withheld">What of it stays behind, because it names a folder of this machine.</param>
public sealed record ExportFolder(
    string Id, string Name, string MountPoint, int Files, long Bytes, IReadOnlyList<string> Withheld);

/// <summary>What exporting the profile would write, and what it would not.</summary>
/// <param name="Mods">The enabled mods, in order.</param>
/// <param name="NotInstalled">Enabled mods with no install finished, which are left out.</param>
/// <param name="Waiting">Downloads the profile still waits for, which are left out.</param>
/// <param name="Withheld">What is left out because it holds a path of this machine.</param>
/// <param name="Unrecognised">How many packages have no origin and a hash to ask about.</param>
public sealed record ExportReport(
    string ProfileName,
    IReadOnlyList<ExportedMod> Mods,
    IReadOnlyList<string> NotInstalled,
    IReadOnlyList<string> Waiting,
    IReadOnlyList<ExportFolder> Overrides,
    IReadOnlyList<string> Withheld,
    int Unrecognised);

/// <param name="Found">How many packages got an origin.</param>
/// <param name="Unreachable">Why a source could not be asked, one for each that could not.</param>
public sealed record Recognition(int Asked, int Found, IReadOnlyList<string> Unreachable);

/// <summary>A profile looked at for export. Holds it as it was then.</summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IExportDraft
{
    ExportReport Report { get; }

    /// <summary>
    /// Asks the download sources about the packages without origin, by MD5, and keeps what they know.
    /// <see cref="Report"/> is up to date when it ends.
    /// </summary>
    /// <param name="progress">Told how many packages were asked about, of how many.</param>
    Task<Recognition> RecogniseAsync(IProgress<(int Done, int Total)>? progress, CancellationToken cancellation);

    /// <summary>Writes the recipe file, whole or not at all.</summary>
    /// <param name="overrides">The <see cref="ExportFolder.Id"/> of each folder to include.</param>
    /// <exception cref="Exception">It could not be written. The message is for the user.</exception>
    Task SaveAsync(string path, IReadOnlyCollection<string> overrides, CancellationToken cancellation);
}

/// <summary>Writes the open profile as a recipe.</summary>
[ImplementedBy(ImplementedBy.Cmm)]
public interface IRecipeExport
{
    /// <summary>
    /// Looks at the open profile as it is now. Called on the UI thread; the work is done off it.
    /// </summary>
    /// <exception cref="InvalidOperationException">No game is open.</exception>
    Task<IExportDraft> ExamineAsync(CancellationToken cancellation);
}
