using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// The scanner used to hold its own list of installable extensions. That made it disagree with the
/// extractor twice over: swapping the extractor for one that reads a different set left the two out
/// of step, and a mod whose name lies about its contents was judged by the name.
/// </summary>
public class ScannerFollowsTheExtractorTests : IDisposable
{
    private readonly string _dir;

    public ScannerFollowsTheExtractorTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Scan_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    /// <summary>
    /// Nexus hosts mods named .zip that are 7z inside, named nothing at all, or carrying whatever
    /// extension the author felt like. All three install, so all three have to be offered.
    /// </summary>
    [Theory]
    [InlineData("honest.zip")]
    [InlineData("lying.rar")]
    [InlineData("noextension")]
    [InlineData("invented.modpack")]
    public async Task AnArchiveIsOfferedWhateverItIsCalled(string fileName)
    {
        WriteZip(Path.Combine(_dir, fileName));

        var found = await Scan(new SharpCompressArchiveExtractor());

        Assert.Equal([fileName], found);
    }

    [Fact]
    public async Task AFileThatIsNotAnArchiveIsNotOffered()
    {
        File.WriteAllText(Path.Combine(_dir, "readme.zip"), "this is not an archive");

        Assert.Empty(await Scan(new SharpCompressArchiveExtractor()));
    }

    /// <summary>Swapping the extractor moves what the scanner lists, with nothing else to edit.</summary>
    [Fact]
    public async Task AnExtractorThatOpensNothingLeavesTheFolderLookingEmpty()
    {
        WriteZip(Path.Combine(_dir, "mod.zip"));

        Assert.Empty(await Scan(new OpensNothing()));
    }

    [Fact]
    public void TheOneThatReadsFoldersAcceptsADirectoryAndNotAFile()
    {
        string file = Path.Combine(_dir, "mod.zip");
        WriteZip(file);
        var extractor = new FolderArchiveExtractor();

        Assert.True(extractor.CanOpen(_dir));
        Assert.False(extractor.CanOpen(file));
    }

    [Fact]
    public void AMissingFileIsAFalseAndNotAThrow()
    {
        Assert.False(new SharpCompressArchiveExtractor().CanOpen(Path.Combine(_dir, "gone.7z")));
    }

    private async Task<List<string>> Scan(IArchiveExtractor extractor)
    {
        var scanner = new LocalModScanner(new PassthroughParser(), new PhysicalFileService(), extractor);
        var mods = await scanner.ScanDirectoryAsync(_dir);
        return mods.Select(m => Path.GetFileName(m.ModRootPath)).Order().ToList();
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
        public Mod? ParseModInfo(string path) => new(Path.GetFileNameWithoutExtension(path), path, 0, true, "Uncategorized");
    }

    private sealed class OpensNothing : IArchiveExtractor
    {
        public bool CanOpen(string archivePath) => false;
        public Task ExtractAsync(string a, string d, IProgress<double>? p = null, CancellationToken ct = default) => Task.CompletedTask;
        public IEnumerable<string> GetFileList(string a) => [];
        public Stream? OpenFileStream(string a, string e) => null;
        public IReadOnlyDictionary<string, Stream> OpenFileStreams(string a, IEnumerable<string> e) => new Dictionary<string, Stream>();
    }
}
