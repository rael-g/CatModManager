using CatModManager.Tests.Support;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Every other test of the extractor's callers mocks <c>IArchiveExtractor</c>, so nothing exercised
/// the real reader against a real archive. A zip is not solid and a 7z is, and the two take different
/// paths inside the extractor — a break on one of them is invisible to a mock.
/// </summary>
[Integration]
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
    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public void OpenFileStreamsReadsSeveralEntriesOutOfANonSolidArchive(string which)
    {
        var extractor = Make(which);

        var opened = extractor.OpenFileStreams(BuildZip(),
            [@"fomod\ModuleConfig.xml", @"fomod\preview.png"]);

        Assert.Equal(2, opened.Count);
        Assert.Equal("<config/>", Read(opened[@"fomod\ModuleConfig.xml"]));
        Assert.Equal("PNGDATA",   Read(opened[@"fomod\preview.png"]));
    }

    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public void OpenFileStreamsIgnoresEntriesTheArchiveDoesNotHave(string which)
    {
        var extractor = Make(which);

        var opened = extractor.OpenFileStreams(BuildZip(), [@"fomod\ModuleConfig.xml", @"nope\absent.xml"]);

        Assert.Single(opened);
        Assert.True(opened.ContainsKey(@"fomod\ModuleConfig.xml"));
    }

    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public void GetFileListReadsANonSolidArchive(string which)
    {
        var files = Make(which).GetFileList(BuildZip()).ToList();

        Assert.Equal(3, files.Count);
        Assert.Contains(@"textures\rock.dds", files);
    }

    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public async Task ExtractAsyncWritesEveryFileOfANonSolidArchive(string which)
    {
        string destination = Path.Combine(_dir, "out");

        await Make(which).ExtractAsync(BuildZip(), destination);

        Assert.True(File.Exists(Path.Combine(destination, "fomod", "ModuleConfig.xml")));
        Assert.True(File.Exists(Path.Combine(destination, "textures", "rock.dds")));
    }

    [Theory]
    [InlineData("sharpcompress")]
    [InlineData("libarchive")]
    public async Task ProgressEndsAtOneHundred(string which)
    {
        double last = -1;

        // Not Progress<double>: that one posts to the ambient synchronization context, so the last
        // report lands whenever the runner gets around to it and the assertion becomes a race.
        await Make(which).ExtractAsync(BuildZip(), Path.Combine(_dir, "out2"), new Recorder(p => last = p));

        Assert.Equal(100, last);
    }

    /// <summary>Reports on the thread that calls it, so what the extractor reported is what the
    /// test sees, without waiting.</summary>
    private sealed class Recorder(Action<double> onReport) : IProgress<double>
    {
        public void Report(double value) => onReport(value);
    }

    private static string Read(Stream s)
    {
        using var reader = new StreamReader(s, Encoding.UTF8);
        return reader.ReadToEnd();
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
