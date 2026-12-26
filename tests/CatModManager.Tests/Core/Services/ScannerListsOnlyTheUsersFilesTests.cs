using CatModManager.Tests.Support;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// The mods folder holds the user's mods and our own bookkeeping side by side — an install extracts
/// into it while it runs. Offering ours as installable hands the user a mod the installer is about
/// to delete underneath them.
/// </summary>
[Integration]
public class ScannerListsOnlyTheUsersFilesTests : IDisposable
{
    private readonly string _dir;

    public ScannerListsOnlyTheUsersFilesTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Ours_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    /// <summary>
    /// The point of the seam: the claimed folder is named like any mod, so nothing but the owner's
    /// answer can keep it off the list. A scanner that recognized our files by their spelling would
    /// list this one.
    /// </summary>
    [Fact]
    public async Task AnEntryTheOwnerClaimsIsNotAMod()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Unremarkable Mod Name"));

        Assert.Empty(await Scan(new ClaimsOne("Unremarkable Mod Name")));
    }

    /// <summary>
    /// Built through <see cref="TempWorkspace"/> rather than by writing its naming here, so that
    /// changing it on one side and not the other fails this test instead of shipping.
    /// </summary>
    [Fact]
    public async Task AnInstallInProgressIsNotOfferedAsAMod()
    {
        using var workspace = new TempWorkspace(_dir);
        File.WriteAllText(Path.Combine(workspace.Path, "half-extracted.esp"), "partial");

        Assert.Empty(await Scan(new TempWorkspace.Paths()));
    }

    /// <summary>A folder the user hid is theirs, and hiding it is how they said not to offer it.</summary>
    [Fact]
    public async Task AHiddenFolderIsNotOfferedEither()
    {
        var hidden = Directory.CreateDirectory(Path.Combine(_dir, ".downloading"));
        if (OperatingSystem.IsWindows()) hidden.Attributes |= FileAttributes.Hidden;

        Assert.Empty(await Scan());
    }

    /// <summary>An archive is something to install, not something to enable.</summary>
    [Fact]
    public async Task AnArchiveSittingInTheFolderIsNotAMod()
    {
        WriteZip(Path.Combine(_dir, "real-mod.zip"));

        Assert.Empty(await Scan());
    }

    [Fact]
    public async Task AnOrdinaryModIsStillFoundNextToOurs()
    {
        using var workspace = new TempWorkspace(_dir);
        Directory.CreateDirectory(Path.Combine(_dir, "real-mod"));

        Assert.Equal(["real-mod"], await Scan(new TempWorkspace.Paths()));
    }

    /// <summary>With nobody claiming anything, everything readable belongs to the user.</summary>
    [Fact]
    public async Task WithNoOwnersNothingIsHeldBack()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Unremarkable Mod Name"));

        Assert.Equal(["Unremarkable Mod Name"], await Scan());
    }

    private async Task<string[]> Scan(params IManagedPath[] owners)
    {
        var scanner = new LocalModScanner(new PhysicalFileService(), owners);
        var mods = await scanner.ScanDirectoryAsync(_dir);
        return mods.Select(m => Path.GetFileName(m.ModRootPath)).Order().ToArray();
    }

    private static void WriteZip(string path)
    {
        using var fs = new FileStream(path, FileMode.Create);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using var w = new StreamWriter(zip.CreateEntry("textures/rock.dds").Open());
        w.Write("DDS");
    }

    private sealed class ClaimsOne(string name) : IManagedPath
    {
        public bool Owns(string path) => Path.GetFileName(path) == name;
    }

}
