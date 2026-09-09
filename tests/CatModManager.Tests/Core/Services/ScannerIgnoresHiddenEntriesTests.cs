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
/// An install extracts into a workspace inside the mods folder, which is the same folder the
/// scanner reads. Listing that workspace offers a half-extracted mod as installable, and clicking
/// it hands the user a mod the installer is about to delete underneath them.
/// </summary>
public class ScannerIgnoresHiddenEntriesTests : IDisposable
{
    private readonly string _dir;

    public ScannerIgnoresHiddenEntriesTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Hidden_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    /// <summary>
    /// Built through <see cref="TempWorkspace"/> rather than by writing its prefix here, so that
    /// changing the prefix on one side and not the other fails this test instead of shipping.
    /// </summary>
    [Fact]
    public async Task AnInstallInProgressIsNotOfferedAsAMod()
    {
        using var workspace = new TempWorkspace(_dir);
        File.WriteAllText(Path.Combine(workspace.Path, "half-extracted.esp"), "partial");

        Assert.Empty(await Scan());
    }

    [Fact]
    public async Task AHiddenArchiveIsNotOfferedEither()
    {
        WriteZip(Path.Combine(_dir, ".downloading.zip"));

        Assert.Empty(await Scan());
    }

    [Fact]
    public async Task AnOrdinaryModIsStillFoundNextToOne()
    {
        using var workspace = new TempWorkspace(_dir);
        WriteZip(Path.Combine(_dir, "real-mod.zip"));

        Assert.Equal(["real-mod.zip"], await Scan());
    }

    private async Task<string[]> Scan()
    {
        var scanner = new LocalModScanner(new PassthroughParser(), new PhysicalFileService(),
                                          new LibArchiveExtractor());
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

    private sealed class PassthroughParser : IModParser
    {
        public Mod? ParseModInfo(string path) =>
            new(Path.GetFileNameWithoutExtension(path), path, 0, true, "Uncategorized");
    }
}
