using CatModManager.Tests.Support;
using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Extracting an archive downloaded from the internet is what this app is for, so the archive is
/// hostile input by default. An entry named <c>../../x</c> must land inside the destination or not at
/// all — never outside it.
///
/// These assertions are deliberately about behaviour rather than about any one library version:
/// the guarantee has to survive the next dependency bump, and the next advisory.
/// </summary>
[Integration]
public class ArchiveEscapeTests : IDisposable
{
    private readonly string _root;
    private readonly string _destination;
    private readonly string _offLimits;

    public ArchiveEscapeTests()
    {
        _root        = Path.Combine(Path.GetTempPath(), "CMM_Escape_" + Guid.NewGuid().ToString("N"));
        _destination = Path.Combine(_root, "destination");
        _offLimits   = Path.Combine(_root, "off-limits");
        Directory.CreateDirectory(_destination);
        Directory.CreateDirectory(_offLimits);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    /// <summary>Builds a zip whose entries are named verbatim, traversal and all.</summary>
    private string ZipWithEntries(params string[] entryNames)
    {
        string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        using var fs  = new FileStream(path, FileMode.Create);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        foreach (string name in entryNames)
        {
            var entry = zip.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write("pwned");
        }
        return path;
    }

    private static void AssertNothingEscaped(string destination, string offLimits)
    {
        Assert.Empty(Directory.GetFileSystemEntries(offLimits));

        string parent = Directory.GetParent(destination)!.FullName;
        foreach (string stray in Directory.GetFileSystemEntries(parent))
        {
            string name = Path.GetFileName(stray);
            Assert.True(name is "destination" or "off-limits" || name.EndsWith(".zip", StringComparison.Ordinal),
                        $"Extraction created '{stray}' outside the destination.");
        }
    }

    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public async Task AnEntryThatClimbsOutOfTheDestinationDoesNotLandOutsideIt(string which)
    {
        string archive = ZipWithEntries("../off-limits/planted.txt");
        var extractor  = Make(which);

        // Refusing the archive outright is a perfectly good answer. Writing outside it is not.
        try { await extractor.ExtractAsync(archive, _destination); }
        catch (Exception) { }

        AssertNothingEscaped(_destination, _offLimits);
        Assert.False(File.Exists(Path.Combine(_offLimits, "planted.txt")));
    }

    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public async Task ADeeplyClimbingEntryDoesNotLandOutsideTheDestination(string which)
    {
        string archive = ZipWithEntries("../../../../../../tmp/cmm_should_not_exist.txt");
        var extractor  = Make(which);

        try { await extractor.ExtractAsync(archive, _destination); }
        catch (Exception) { }

        AssertNothingEscaped(_destination, _offLimits);
        Assert.False(File.Exists("/tmp/cmm_should_not_exist.txt"));
    }

    /// <summary>
    /// The advisory that prompted these tests was about *directory* entries specifically, which the
    /// extractor skips — so this pins the case the reading of the code suggested we were safe from.
    /// </summary>
    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public async Task ADirectoryEntryThatClimbsOutDoesNotCreateADirectoryOutside(string which)
    {
        string path = Path.Combine(_root, "dirtrav.zip");
        using (var fs  = new FileStream(path, FileMode.Create))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            zip.CreateEntry("../off-limits/planted-dir/");
            var entry = zip.CreateEntry("harmless.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("ok");
        }

        var extractor = Make(which);
        try { await extractor.ExtractAsync(path, _destination); }
        catch (Exception) { }

        Assert.False(Directory.Exists(Path.Combine(_offLimits, "planted-dir")));
        AssertNothingEscaped(_destination, _offLimits);
    }

    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public async Task AnOrdinaryArchiveStillExtracts(string which)
    {
        string archive = ZipWithEntries("readme.txt", "textures/rock.dds");
        var extractor  = Make(which);

        await extractor.ExtractAsync(archive, _destination);

        Assert.True(File.Exists(Path.Combine(_destination, "readme.txt")));
        Assert.True(File.Exists(Path.Combine(_destination, "textures", "rock.dds")));
    }

    /// <summary>
    /// Both implementations, because these are the guarantees the app depends on, not one library's
    /// behaviour. A swap that quietly loses one of them is the failure this file exists to prevent.
    /// </summary>
    private static IArchiveExtractor Make(string which) => which switch
    {
        "sharpcompress" => new SharpCompressArchiveExtractor(),
        "libarchive"    => new LibArchiveExtractor(),
        _               => throw new ArgumentOutOfRangeException(nameof(which), which, null)
    };
}
