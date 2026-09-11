using CatModManager.Tests.Support;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Vfs;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Tests.Regression;

[Integration]
public class CriticalBugTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ILogService _logService;
    private readonly MockPathService _pathService;

    public CriticalBugTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CMM_Critical_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _logService = new LogService("");
        _pathService = new MockPathService { BaseDataPath = _tempDir };
    }

    [Fact]
    public void SimpleConflictResolver_MUST_Scan_Root_Even_With_Forbidden_Name()
    {
        var resolver = new SimpleConflictResolver(_logService, new SharpCompressArchiveExtractor());
        // The root itself carries the reserved suffix, which the scanner also uses to skip backups.
        string backupDir = Path.Combine(_tempDir, "Game.CMM_base"); 
        Directory.CreateDirectory(backupDir);
        File.WriteAllText(Path.Combine(backupDir, "test.txt"), "data");

        var result = resolver.ResolveConflicts(new List<Mod>(), backupDir, null, null);

        // ASSERT
        Assert.True(result.ContainsKey("test.txt"), "The scanner skipped the root because its own name contains 'CMM_base'.");
    }

    private class MockPathService : ICatPathService {
        public string BaseDataPath { get; set; } = "";
        public string ProfilesPath => Path.Combine(BaseDataPath, "profiles");
        public string GameSupportsPath => Path.Combine(BaseDataPath, "game_definitions");
        public string DownloadsPath => Path.Combine(BaseDataPath, "downloads");
        public string GetProfilePath(string n) => Path.Combine(ProfilesPath, n + ".toml");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }
}
