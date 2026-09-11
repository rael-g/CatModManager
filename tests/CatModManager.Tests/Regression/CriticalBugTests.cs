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

    /// <summary>
    /// The whole-folder swap an old build could leave behind is still undone on the way in. It is
    /// not a mount this version makes, so there is nothing to adopt and nothing to ask about.
    /// </summary>
    [Fact]
    public void AFolderSwappedByAnOldBuildIsPutBackOnStartup()
    {
        var state = new VfsStateService(new AppDatabase(_pathService), _logService);
        var orchestrator = new VfsOrchestrationService(
            new SimpleConflictResolver(_logService, new SharpCompressArchiveExtractor()),
            new NullHardlinkStateStore(),
            state,
            _logService,
            null);
        string original = Path.Combine(_tempDir, "GameFolder");
        string backup = Path.Combine(_tempDir, ".GameFolder.CMM_base");
        Directory.CreateDirectory(backup);
        
        state.RegisterMount(original, backup);

        orchestrator.AdoptExistingMounts();

        Assert.True(Directory.Exists(original), "Startup did not restore the original folder.");
        Assert.False(Directory.Exists(backup), "Startup left the backup folder behind.");
    }

    private class MockPathService : ICatPathService {
        public string BaseDataPath { get; set; } = "";
        public string ProfilesPath => Path.Combine(BaseDataPath, "profiles");
        public string GameSupportsPath => Path.Combine(BaseDataPath, "game_definitions");
        public string ActiveMountsFile => Path.Combine(BaseDataPath, "active_mounts.toml");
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
