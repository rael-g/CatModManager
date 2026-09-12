using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using CatModManager.Tests.Support;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Core.Services;

[Integration]
public class ProfileAndScannerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly IFileService _fileService;

    public ProfileAndScannerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ScannerTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _fileService = new PhysicalFileService();
    }

    [Fact]
    public async Task LocalModScanner_Detects_Folders()
    {
        var scanner = new LocalModScanner(_fileService, new SharpCompressArchiveExtractor());
        string modPath = Path.Combine(_tempDir, "TestMod");
        Directory.CreateDirectory(modPath);

        var mods = await scanner.ScanDirectoryAsync(_tempDir);
        Assert.Single(mods);
        Assert.Equal("TestMod", mods.First().Name);
    }

    public void Dispose() { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
}
