using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>A mapping comes from an installer, a plugin or a file of a stranger.</summary>
[Integration]
public sealed class MappingStaysInsideTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-inside-" + Path.GetRandomFileName());
    private readonly ModManagementService _service =
        new(new PhysicalFileService(), new MockLogService(), new LibArchiveExtractor());

    private string Mods => Path.Combine(_root, "mods");

    public MappingStaysInsideTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string Package()
    {
        var staged = Path.Combine(_root, "staged");
        Directory.CreateDirectory(Path.Combine(staged, "textures"));
        File.WriteAllText(Path.Combine(staged, "textures", "a.dds"), "a");
        var zip = Path.Combine(_root, "package.zip");
        ZipFile.CreateFromDirectory(staged, zip);
        return zip;
    }

    [Theory]
    [InlineData(@"textures\a.dds", @"..\..\escaped.dds")]
    [InlineData(@"textures", @"..\escaped")]
    [InlineData(@"..\..\package.zip", "stolen.zip")]
    public async Task AMoveThatLeavesItsFolderFailsTheInstall(string source, string destination)
    {
        var mapping = new FileMapping([new FileMove(source, destination)]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _service.InstallModFromMappingAsync(Package(), "Mod", Mods, mapping));

        Assert.False(File.Exists(Path.Combine(_root, "escaped.dds")));
        Assert.False(Directory.Exists(Path.Combine(Mods, "escaped")));
        Assert.False(File.Exists(Path.Combine(Mods, "Mod", "stolen.zip")));
    }

    [Theory]
    [InlineData(@"\textures\a.dds")]
    [InlineData("/textures/a.dds")]
    public async Task ADestinationWrittenFromTheRootIsTheModRoot(string destination)
    {
        var mapping = new FileMapping([new FileMove(@"textures\a.dds", destination)]);

        var copied = new List<FileMove>();

        var folder = await _service.InstallModFromMappingAsync(Package(), "Mod", Mods, mapping, copied: copied);

        Assert.True(File.Exists(Path.Combine(folder, "textures", "a.dds")));
        Assert.Equal(new FileMove(@"textures\a.dds", @"textures\a.dds"), Assert.Single(copied));
    }
}
