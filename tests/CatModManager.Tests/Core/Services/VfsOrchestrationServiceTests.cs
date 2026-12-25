using CatModManager.Tests.Support;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.VirtualFileSystem;
namespace CatModManager.Tests.Core.Services;

[Integration]
public class VfsOrchestrationServiceTests
{
    private readonly MockLogService _logService = new();
    private readonly MockConflictResolver _resolver = new();

    private readonly FakeDriver _driver = new();

    private VfsOrchestrationService CreateService(IEnumerable<IVfsLifecycleHook>? hooks = null)
    {
        return new VfsOrchestrationService(
            _resolver,
            new NullHardlinkStateStore(),
            _logService,
            hooks?.ToList(),
            (_, _) => _driver);
    }

    /// <summary>
    /// A game folder that is valid on whatever OS the suite runs on. A hardcoded "C:\Game" is a
    /// relative path to nothing on Linux, and the real driver then fails to mount.
    /// </summary>
    private static string GameFolder => Path.Combine(Path.GetTempPath(), "CMM_VfsOrchestration");

    [Fact]
    public async Task MountAsync_ReturnsFailure_WhenNoGamePathProvided()
    {
        var service = CreateService();
        var result = await service.MountAsync(new MountOptions { GameFolderPath = "" });
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task MountAsync_CallsLifecycleHooks_BeforeMount()
    {
        var hook = new MockVfsHook();
        var service = CreateService(new[] { hook });
        
        await service.MountAsync(new MountOptions { 
            GameFolderPath = GameFolder, 
            ActiveMods = new List<Mod>(),
            MountPoints = new List<MountPointDef> { new MountPointDef("default", "Default", "") }
        });

        Assert.True(hook.BeforeMountCalled);
    }

    [Fact]
    public async Task MountAsync_SaysItIsAboutToMountBeforeAnyHookRuns()
    {
        var hook = new MockVfsHook();
        var hookHadRun = true;
        var service = new VfsOrchestrationService(
            _resolver, new NullHardlinkStateStore(), _logService, [hook], (_, _) => _driver,
            beforeMount: () => hookHadRun = hook.BeforeMountCalled);

        await service.MountAsync(new MountOptions {
            GameFolderPath = GameFolder,
            MountPoints = new List<MountPointDef> { new MountPointDef("default", "Default", "") }
        });

        Assert.False(hookHadRun);
    }

    [Fact]
    public async Task MountAsync_TellsTheHooksWhichProfileIsGoingUp()
    {
        var hook = new MockVfsHook();
        var service = CreateService(new[] { hook });

        await service.MountAsync(new MountOptions {
            GameFolderPath = GameFolder,
            ProfileId = 7,
            MountPoints = new List<MountPointDef> { new MountPointDef("default", "Default", "") }
        });

        Assert.Equal(7, hook.ProfileId);
    }

    [Fact]
    public async Task MountAsync_ReturnsAndLogsWhatAHookWarnsOf()
    {
        var service = CreateService(new[] { new MockVfsHook { Warning = "Not quite." } });
        var logged = new List<string>();
        _logService.OnLog += entry => logged.Add(entry.Text);

        var result = await service.MountAsync(new MountOptions {
            GameFolderPath = GameFolder,
            MountPoints = new List<MountPointDef> { new MountPointDef("default", "Default", "") }
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(["Not quite."], result.Warnings);
        Assert.Contains(logged, m => m.Contains("Not quite."));
    }

    [Fact]
    public async Task UnmountAsync_CallsLifecycleHooks_AfterUnmount()
    {
        var hook = new MockVfsHook();
        var service = CreateService(new[] { hook });
        
        await service.MountAsync(new MountOptions { 
            GameFolderPath = GameFolder, 
            ActiveMods = new List<Mod> { new Mod("T", "P", 1) },
            MountPoints = new List<MountPointDef> { new MountPointDef("default", "Default", "") }
        });

        await service.UnmountAsync();

        Assert.True(hook.AfterUnmountCalled);
    }

    /// <summary>Deploying the same files over themselves has nothing to mean.</summary>
    [Fact]
    public async Task MountAsync_ReturnsFailure_IfTheSameGameAndProfileIsAlreadyMounted()
    {
        var service = CreateService();
        var options = new MountOptions {
            GameFolderPath = GameFolder,
            ActiveMods = new List<Mod> { new Mod("Test", "Path", 1) },
            MountPoints = new List<MountPointDef> { new MountPointDef("default", "Default", "") }
        };

        await service.MountAsync(options);
        Assert.True(service.IsMounted);

        var result = await service.MountAsync(options);
        Assert.False(result.IsSuccess);
    }

    /// <summary>
    /// Two games are two folders and share nothing, so the mechanism deploys both. Allowing only one
    /// at a time is a rule, and a rule has to live somewhere it can be argued with — welded in here
    /// it would be a decision nobody could revisit.
    /// </summary>
    [Fact]
    public async Task MountAsync_AllowsASecondGameAlongsideTheFirst()
    {
        var service = TwoGameService();

        Assert.True((await service.MountAsync(OptionsFor(gameId: 1, "Skyrim"))).IsSuccess);
        var second = await service.MountAsync(OptionsFor(gameId: 2, "Fallout"));

        Assert.True(second.IsSuccess);
        Assert.Equal(
            [new MountOwner(1, "Default"), new MountOwner(2, "Default")],
            service.MountedOwners);
    }

    /// <summary>A mount taken down is the one that was asked for, and only that one.</summary>
    [Fact]
    public async Task UnmountAsync_TakesDownOnlyTheGameItWasAskedAbout()
    {
        var service = TwoGameService();
        await service.MountAsync(OptionsFor(gameId: 1, "Skyrim"));
        await service.MountAsync(OptionsFor(gameId: 2, "Fallout"));

        var result = await service.UnmountAsync(new MountOwner(1, "Default"));

        Assert.True(result.IsSuccess);
        Assert.True(service.IsMounted);
        Assert.Equal([new MountOwner(2, "Default")], service.MountedOwners);
    }

    [Fact]
    public async Task UnmountAsync_WithNobodyNamedTakesDownEverything()
    {
        var service = TwoGameService();
        await service.MountAsync(OptionsFor(gameId: 1, "Skyrim"));
        await service.MountAsync(OptionsFor(gameId: 2, "Fallout"));

        await service.UnmountAsync();

        Assert.False(service.IsMounted);
        Assert.Empty(service.MountedOwners);
    }

    /// <summary>
    /// A driver per target, unlike the shared one the rest of these use: two deployments that share
    /// a driver share its mounted flag, and taking one down would report the other down too.
    /// </summary>
    private VfsOrchestrationService TwoGameService() => new(
        _resolver, new NullHardlinkStateStore(), _logService, null, (_, _) => new FakeDriver());

    private static MountOptions OptionsFor(long gameId, string folderName) => new()
    {
        GameFolderPath = Path.Combine(Path.GetTempPath(), "CMM_TwoGames", folderName),
        GameId         = gameId,
        ProfileName    = "Default",
        ActiveMods     = new List<Mod> { new Mod("Test", "Path", 1) },
        MountPoints    = new List<MountPointDef> { new MountPointDef("default", "Default", "") },
    };

    /// <summary>
    /// Mount points overlap by design: a "Game Root" with Path "" contains a "Data" with Path
    /// "Data", so a mod nesting its files under its own Data/ folder lands on exactly the same
    /// physical file as a mod on the Data mount point that does not. Deployed by independent
    /// drivers, the second sets the first one's hard link aside as if it were the game's original
    /// file — which is how a mod file ends up restored into the game folder,
    /// permanently, on unmount.
    /// </summary>
    [Fact]
    public async Task MountAsync_WhenTwoMountPointsClaimTheSameFile_OnlyTheHigherPriorityModDeploys()
    {
        string root = Path.Combine(Path.GetTempPath(), "CMM_Overlap_" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "Game");
        string modA = Path.Combine(root, "ModA");   // for the Data mount point
        string modB = Path.Combine(root, "ModB");   // for the Root mount point, nested under Data/

        Directory.CreateDirectory(Path.Combine(game, "Data"));
        Directory.CreateDirectory(Path.Combine(modA, "meshes"));
        Directory.CreateDirectory(Path.Combine(modB, "Data", "meshes"));
        File.WriteAllText(Path.Combine(modA, "meshes", "x.hkx"), "A");
        File.WriteAllText(Path.Combine(modB, "Data", "meshes", "x.hkx"), "B");

        try
        {
            var maps = new Dictionary<string, List<string>>();
            var service = new VfsOrchestrationService(
                new SimpleConflictResolver(_logService),
                new NullHardlinkStateStore(), _logService, null,
                (_, _) => new CapturingDriver(maps));

            await service.MountAsync(new MountOptions
            {
                GameFolderPath = game,
                MountPoints =
                [
                    new MountPointDef { Id = "data", Name = "Data",      Path = "Data" },
                    new MountPointDef { Id = "root", Name = "Game Root", Path = ""     },
                ],
                ActiveMods =
                [
                    new Mod("A", modA, 1) { MountPointId = "data" },
                    new Mod("B", modB, 5) { MountPointId = "root" },
                ]
            });

            var dataMap = maps[Path.Combine(game, "Data")];
            var rootMap = maps[game];

            Assert.DoesNotContain(@"meshes\x.hkx", dataMap);
            Assert.Contains(@"Data\meshes\x.hkx", rootMap);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>
    /// The name a file is deployed under is the plugin's to decide: a target where the file name
    /// itself carries meaning cannot be served by the name the mod author happened to choose.
    /// </summary>
    [Fact]
    public async Task ADeployPathRewriterDecidesTheNameTheMountWritesUnder()
    {
        await WithRewriter(
            rewriter: new PriorityPrefixRewriter(),
            mods: [("Mod", 7, ["icons.pak"])],
            assert: (deployed, _) =>
            {
                Assert.Contains("007_icons.pak", deployed);
                Assert.DoesNotContain("icons.pak", deployed);
            });
    }

    /// <summary>
    /// A rewriter is handed the mod that won the file, not every mod that claimed it. Renaming by a
    /// loser's priority would order the deployment by a file that was never deployed.
    /// </summary>
    [Fact]
    public async Task ARewriterSeesTheModThatWonTheFile()
    {
        await WithRewriter(
            rewriter: new PriorityPrefixRewriter(),
            mods: [("Loser", 2, ["icons.pak"]), ("Winner", 9, ["icons.pak"])],
            assert: (deployed, _) =>
            {
                Assert.Contains("009_icons.pak", deployed);
                Assert.DoesNotContain("002_icons.pak", deployed);
            });
    }

    /// <summary>
    /// The file already standing on the wanted name has to be deployed too, so the rename is
    /// refused rather than served by dropping one of them.
    /// </summary>
    [Fact]
    public async Task ARenameOntoAFileAlreadyBeingDeployedIsRefused()
    {
        await WithRewriter(
            rewriter: new FixedNameRewriter("taken.pak"),
            mods: [("Mod", 1, ["icons.pak", "taken.pak"])],
            assert: (deployed, log) =>
            {
                Assert.Contains("icons.pak", deployed);
                Assert.Contains("taken.pak", deployed);
                Assert.Contains(log, m => m.Contains("already taken"));
            });
    }

    /// <summary>Mounts real mod folders through a rewriter and reports what the driver was handed.</summary>
    private async Task WithRewriter(
        IDeployPathRewriter rewriter,
        (string Name, int Priority, string[] Files)[] mods,
        Action<List<string>, List<string>> assert,
        string mountPath = "")
    {
        string root = Path.Combine(Path.GetTempPath(), "CMM_Rewrite_" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "Game");
        Directory.CreateDirectory(game);

        var activeMods = new List<Mod>();
        foreach (var (name, priority, files) in mods)
        {
            string modRoot = Path.Combine(root, name);
            Directory.CreateDirectory(modRoot);
            foreach (var file in files)
                File.WriteAllText(Path.Combine(modRoot, file), name);
            activeMods.Add(new Mod(name, modRoot, priority));
        }

        var logged = new List<string>();
        _logService.OnLog += e => logged.Add(e.Text);

        try
        {
            var maps = new Dictionary<string, List<string>>();
            var service = new VfsOrchestrationService(
                new SimpleConflictResolver(_logService),
                new NullHardlinkStateStore(), _logService, null,
                (_, _) => new CapturingDriver(maps),
                pathRewriters: [rewriter]);

            await service.MountAsync(new MountOptions
            {
                GameFolderPath = game,
                MountPoints    = [new MountPointDef { Id = "mp", Name = "Mount", Path = mountPath }],
                ActiveMods     = activeMods
            });

            assert(maps[MountPointDef.Resolve(mountPath, game)], logged);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private class PriorityPrefixRewriter : IDeployPathRewriter
    {
        public string? Rewrite(string destination, IModInfo owner) =>
            $"{owner.Priority:D3}_{destination}";
    }

    /// <param name="onlyWhenAsked">
    /// The path the rewriter answers to, spelled as it expects to be asked. Null answers to anything
    /// but the name it hands out, which would otherwise rename its own answer forever.
    /// </param>
    private class FixedNameRewriter(string name, string? onlyWhenAsked = null) : IDeployPathRewriter
    {
        public string? Rewrite(string destination, IModInfo owner) =>
            onlyWhenAsked != null
                ? destination == onlyWhenAsked ? name : null
                : destination == name ? null : name;
    }

    /// <summary>
    /// A mount point deeper than the game folder describes the same file differently, and a plugin
    /// asked in those terms would have to know which mount point carried it to answer at all.
    /// </summary>
    [Fact]
    public async Task ARewriterIsAskedInPathsRelativeToTheGameFolder()
    {
        await WithRewriter(
            rewriter: new FixedNameRewriter(@"Data\seen.pak", onlyWhenAsked: @"Data\icons.pak"),
            mods: [("Mod", 3, ["icons.pak"])],
            mountPath: "Data",
            assert: (deployed, _) => Assert.Contains("seen.pak", deployed));
    }

    /// <summary>
    /// A mount point writes below itself and nowhere else, so a rename that climbs out of it names
    /// a file this deployment cannot produce.
    /// </summary>
    [Fact]
    public async Task ARenameThatLeavesTheMountPointIsRefused()
    {
        await WithRewriter(
            rewriter: new FixedNameRewriter(@"elsewhere\icons.pak"),
            mods: [("Mod", 1, ["icons.pak"])],
            mountPath: "Data",
            assert: (deployed, log) =>
            {
                Assert.Contains("icons.pak", deployed);
                Assert.Contains(log, m => m.Contains("outside this mount point"));
            });
    }

    /// <summary>
    /// Dragon Age reads from Documents, and a path relative to the game folder for a mount point
    /// that is not below it is a climb out of it — a spelling that says nothing about the file and
    /// changes with where the game happens to be installed. The mount point's own id says it.
    /// </summary>
    [Fact]
    public async Task AMountPointOutsideTheGameFolderIsNamedByItsId()
    {
        string outside = Path.Combine(
            Path.GetTempPath(), "CMM_Outside_" + Guid.NewGuid().ToString("N"));

        try
        {
            await WithRewriter(
                rewriter: new FixedNameRewriter(
                    @"mp:seen.pak", onlyWhenAsked: @"mp:icons.pak"),
                mods: [("Mod", 3, ["icons.pak"])],
                mountPath: outside,
                assert: (deployed, _) => Assert.Contains("seen.pak", deployed));
        }
        finally { try { Directory.Delete(outside, true); } catch { } }
    }

    /// <summary>
    /// The guard holds in the qualified namespace too: a rename spelled without the id names a file
    /// below the game folder, which this mount point cannot write to any more than it could before.
    /// </summary>
    [Fact]
    public async Task ARenameThatDropsTheMountPointIdIsRefused()
    {
        string outside = Path.Combine(
            Path.GetTempPath(), "CMM_Outside_" + Guid.NewGuid().ToString("N"));

        try
        {
            await WithRewriter(
                rewriter: new FixedNameRewriter(@"Data\icons.pak"),
                mods: [("Mod", 1, ["icons.pak"])],
                mountPath: outside,
                assert: (deployed, log) =>
                {
                    Assert.Contains("icons.pak", deployed);
                    Assert.Contains(log, m => m.Contains("outside this mount point"));
                });
        }
        finally { try { Directory.Delete(outside, true); } catch { } }
    }

    /// <summary>Records what each mount point was actually handed, without touching the disk.</summary>
    private class CapturingDriver : CatModManager.VirtualFileSystem.IFileSystemDriver
    {
        private readonly Dictionary<string, List<string>> _maps;
        public CapturingDriver(Dictionary<string, List<string>> maps) => _maps = maps;
        public bool IsMounted { get; private set; }

        public void Mount(string mountPoint, CatModManager.VirtualFileSystem.IFileSystem fs)
        {
            var found = new List<string>();
            Walk(fs, "", found);
            _maps[mountPoint] = found;
            IsMounted = true;
        }

        private static void Walk(CatModManager.VirtualFileSystem.IFileSystem fs, string dir, List<string> into)
        {
            foreach (var name in fs.ReadDirectory(dir))
            {
                string rel = string.IsNullOrEmpty(dir) ? name : dir + Path.DirectorySeparatorChar + name;
                var info = fs.GetInfo(rel);
                if (info == null) continue;
                if (info.IsDirectory) Walk(fs, rel, into);
                else into.Add(rel.Replace('/', '\\'));
            }
        }

        public void Unmount() => IsMounted = false;
        public void Dispose() => Unmount();
    }


    /// <summary>
    /// Stands in for the real deployment driver so these tests exercise orchestration only —
    /// no FUSE mount, no hard links, no disk.
    /// </summary>
    private class FakeDriver : CatModManager.VirtualFileSystem.IFileSystemDriver
    {
        public bool IsMounted { get; private set; }
        public int MountCount { get; private set; }

        public void Mount(string mountPoint, CatModManager.VirtualFileSystem.IFileSystem fs)
        {
            MountCount++;
            IsMounted = true;
        }

        public void Unmount() => IsMounted = false;
        public void Dispose() => Unmount();
    }

    private class MockVfsHook : IVfsLifecycleHook
    {
        public bool BeforeMountCalled { get; private set; }
        public bool AfterUnmountCalled { get; private set; }
        public long ProfileId { get; private set; }
        public string? Warning { get; init; }
        public Task OnBeforeMountAsync(MountInfo info)
        {
            BeforeMountCalled = true;
            ProfileId = info.ProfileId;
            if (Warning != null) info.Warn(Warning);
            return Task.CompletedTask;
        }
        public Task OnAfterUnmountAsync(string gameFolder) { AfterUnmountCalled = true; return Task.CompletedTask; }
    }


    private class MockConflictResolver : IConflictResolver
    {
        private readonly IArchiveExtractor _extractor = new SharpCompressArchiveExtractor();
        public IDictionary<string, IFileSource> ResolveConflicts(IEnumerable<Mod> mods, string? baseFolderPath, string? dataSubFolder = null, IReadOnlyCollection<string>? excludedPaths = null, IDictionary<string, Mod>? owners = null) => new Dictionary<string, IFileSource>();
        public IReadOnlyList<ConflictReport> GetConflictReport(IEnumerable<Mod> activeMods) => Array.Empty<ConflictReport>();
    }
}
