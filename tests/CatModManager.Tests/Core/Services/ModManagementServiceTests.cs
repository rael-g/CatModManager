using CatModManager.Tests.Support;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Core.Models;
namespace CatModManager.Tests.Core.Services;

[Integration]
public class ModManagementServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly MockFileService _fileService;
    private readonly MockLogService _logService;
    private readonly ModManagementService _service;

    public ModManagementServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CMM_ModMgmt_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _fileService = new MockFileService();
        _logService = new MockLogService();
        _service = new ModManagementService(_fileService, _logService, new SharpCompressArchiveExtractor());
    }







    [Fact]
    public async Task InstallModFromMappingAsync_CreatesTargetBase()
    {
        string targetBase = Path.Combine(_tempDir, "TargetMapping");
        string archivePath = Path.Combine(_tempDir, "mapping.zip");
        File.WriteAllBytes(archivePath, [0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);

        try { await _service.InstallModFromMappingAsync(archivePath, "MappedMod", targetBase, new FileMapping()); }
        catch { }

        Assert.True(Directory.Exists(targetBase));
    }




    /// <summary>
    /// The name the user types is a label; the folder it lands in is a path. A separator in the
    /// label must not become one on disk.
    /// </summary>
    [Theory]
    [InlineData("Armour / Weapons", "Armour   Weapons")]
    [InlineData("..", "Mod")]
    [InlineData("   ", "Mod")]
    [InlineData("Better Combat v1.2", "Better Combat v1.2")]
    public void SafeFolderName_KeepsTheNameInsideOneFolder(string typed, string expected)
        => Assert.Equal(expected, ModManagementService.SafeFolderName(typed));


    private class MockFileService : StubFileService
    {
        public override bool FileExists(string p) => File.Exists(p);
        public override bool DirectoryExists(string p) => Directory.Exists(p);
        public override void CreateDirectory(string p) => Directory.CreateDirectory(p);
        public override void CopyFile(string s, string d, bool o) => File.Copy(s, d, o);
        public override void CopyDirectory(string s, string d)
        {
            Directory.CreateDirectory(d);
            foreach (string file in Directory.GetFiles(s, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(s, file);
                string dest = Path.Combine(d, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest);
            }
        }
        public override void DeleteFile(string p) => File.Delete(p);
        public override void DeleteDirectory(string p, bool r) => Directory.Delete(p, r);
        public override void MoveDirectory(string f, string t) => Directory.Move(f, t);
        public override void WriteAllText(string path, string contents) => File.WriteAllText(path, contents);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }
}
