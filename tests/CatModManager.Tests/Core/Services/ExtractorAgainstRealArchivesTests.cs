using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Every other test of the extractor's callers mocks <c>IArchiveExtractor</c>, so nothing exercised
/// the real reader against a real archive. A zip is not solid and a 7z is, and the two take different
/// paths inside the extractor — a break on one of them is invisible to a mock.
/// </summary>
public class ExtractorAgainstRealArchivesTests : IDisposable
{
    private readonly string _dir;

    public ExtractorAgainstRealArchivesTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Real_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private string BuildZip()
    {
        string path = Path.Combine(_dir, "mod.zip");
        using var fs  = new FileStream(path, FileMode.Create);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        Add(zip, "fomod/ModuleConfig.xml", "<config/>");
        Add(zip, "fomod/preview.png",      "PNGDATA");
        Add(zip, "textures/rock.dds",      "DDS");
        return path;

        static void Add(ZipArchive zip, string name, string body)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(body);
        }
    }

    /// <summary>
    /// The FOMOD parser reads the config and the wizard images through this call, and most mods ship
    /// as a zip. It is the path with a real user behind it and no test of its own.
    /// </summary>
    [Fact]
    public void OpenFileStreamsReadsSeveralEntriesOutOfANonSolidArchive()
    {
        var extractor = new SharpCompressArchiveExtractor();

        var opened = extractor.OpenFileStreams(BuildZip(),
            [@"fomod\ModuleConfig.xml", @"fomod\preview.png"]);

        Assert.Equal(2, opened.Count);
        Assert.Equal("<config/>", Read(opened[@"fomod\ModuleConfig.xml"]));
        Assert.Equal("PNGDATA",   Read(opened[@"fomod\preview.png"]));
    }

    [Fact]
    public void OpenFileStreamsIgnoresEntriesTheArchiveDoesNotHave()
    {
        var extractor = new SharpCompressArchiveExtractor();

        var opened = extractor.OpenFileStreams(BuildZip(), [@"fomod\ModuleConfig.xml", @"nope\absent.xml"]);

        Assert.Single(opened);
        Assert.True(opened.ContainsKey(@"fomod\ModuleConfig.xml"));
    }

    [Fact]
    public void GetFileListReadsANonSolidArchive()
    {
        var files = new SharpCompressArchiveExtractor().GetFileList(BuildZip()).ToList();

        Assert.Equal(3, files.Count);
        Assert.Contains(@"textures\rock.dds", files);
    }

    [Fact]
    public async Task ExtractAsyncWritesEveryFileOfANonSolidArchive()
    {
        string destination = Path.Combine(_dir, "out");

        await new SharpCompressArchiveExtractor().ExtractAsync(BuildZip(), destination);

        Assert.True(File.Exists(Path.Combine(destination, "fomod", "ModuleConfig.xml")));
        Assert.True(File.Exists(Path.Combine(destination, "textures", "rock.dds")));
    }

    [Fact]
    public async Task ProgressEndsAtOneHundred()
    {
        double last = -1;
        var progress = new Progress<double>(p => last = p);

        await new SharpCompressArchiveExtractor().ExtractAsync(BuildZip(), Path.Combine(_dir, "out2"), progress);

        // Progress<T> posts asynchronously; give the callback a chance to land.
        for (int i = 0; i < 50 && last < 100; i++) await Task.Delay(10);
        Assert.Equal(100, last);
    }

    private static string Read(Stream s)
    {
        using var reader = new StreamReader(s, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
