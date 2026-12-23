using System;
using System.Collections.Generic;
using System.IO;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.NexusMods;
using CmmPlugin.NexusMods.Tabs;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

/// <summary>
/// What the INFO section says about a required mod. The download record is the only thing tying a
/// Nexus mod id to a folder on disk, so these cover what it can and cannot answer.
/// </summary>
[Integration]
public class NexusRequirementStateTests : IDisposable
{
    private readonly string                  _tempDir;
    private readonly NexusDatabase           _db;
    private readonly NexusModTrackingService _tracking;
    private readonly FakeState               _state = new();

    public NexusRequirementStateTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CMM_NexusReq_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db       = new NexusDatabase(_tempDir);
        _tracking = new NexusModTrackingService(_db);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_tempDir)) return;
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_tempDir, true);
    }

    private NexusModInfoSection Section() =>
        new(_tracking, new NexusApiService(_db, new FakeLogger()), _state, new FakeLogger());

    private static NexusModRequirement Requires(int modId) =>
        new() { ModId = modId.ToString(), ModName = "Codeware" };

    private string InstalledFolder(string name)
    {
        string path = Path.Combine(_tempDir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void ARequirementNobodyDownloadedIsMissing()
    {
        Assert.Equal(NexusModInfoSection.RequirementState.Missing,
                     Section().StateOf(Requires(7780)));
    }

    [Fact]
    public void ARequirementInstalledAndEnabledIsPresent()
    {
        string folder = InstalledFolder("Codeware");
        _tracking.Track(folder, 7780, 1, "1.0", "cyberpunk2077");
        _state.ActiveMods = [new FakeMod(folder)];

        Assert.Equal(NexusModInfoSection.RequirementState.Present,
                     Section().StateOf(Requires(7780)));
    }

    /// <summary>
    /// Installed but left out of the open profile. Saying "missing" would be wrong — it is right
    /// there — and saying nothing would hide that it will not be in the game.
    /// </summary>
    [Fact]
    public void ARequirementOnDiskButNotInTheProfileIsDisabled()
    {
        string folder = InstalledFolder("Codeware");
        _tracking.Track(folder, 7780, 1, "1.0", "cyberpunk2077");

        Assert.Equal(NexusModInfoSection.RequirementState.Disabled,
                     Section().StateOf(Requires(7780)));
    }

    /// <summary>
    /// The download record outlives the mod: nothing deletes it when the folder goes. What the disk
    /// says wins.
    /// </summary>
    [Fact]
    public void ARequirementUninstalledAfterBeingTrackedIsMissing()
    {
        string folder = Path.Combine(_tempDir, "Codeware");
        _tracking.Track(folder, 7780, 1, "1.0", "cyberpunk2077");

        Assert.Equal(NexusModInfoSection.RequirementState.Missing,
                     Section().StateOf(Requires(7780)));
    }

    [Fact]
    public void ARequirementHostedElsewhereIsNotClaimedEitherWay()
    {
        var external = new NexusModRequirement
        {
            ModName             = "Cyber Engine Tweaks",
            ExternalRequirement = true,
            Url                 = "https://example.invalid/cet",
        };

        Assert.Equal(NexusModInfoSection.RequirementState.Unknown, Section().StateOf(external));
    }

    private sealed class FakeMod(string path) : IModInfo
    {
        public string Name        { get; set; } = Path.GetFileName(path);
        public string Version     { get; set; } = "1.0.0";
        public string Group    { get; set; } = "Uncategorized";
        public System.Collections.Generic.IReadOnlyList<string> Groups => [Group];
        public void JoinGroup(string group) { }
        public void LeaveGroup(string group) { }
        public string? MountPointId { get; set; }
        public string ModRootPath { get; }      = path;
        public bool   IsEnabled   { get; set; } = true;
        public int    Priority    => 0;
    }

    private sealed class FakeLogger : IPluginLogger
    {
        public void Log(string message) { }
        public void LogError(string message, Exception? ex = null) { }
    }

    private sealed class FakeState : IModManagerState
    {
        public IReadOnlyList<IModInfo> ActiveMods { get; set; } = [];
        public IReadOnlyList<IModInfo> AllMods    => ActiveMods;

        public IReadOnlyList<MountPoint> MountPoints => [];
        public string? DataFolderPath      => null;
        public string? ModsFolderPath      => null;
        public string? DownloadsFolderPath => null;
        public string? GameExecutablePath  => null;
        public string? GameId              => null;
        public int     SteamAppId          => 0;
        public string? WinePrefixPath      => null;
        public string? NexusDomain         => "cyberpunk2077";
        public string? CurrentProfileName  => "Default";

        public event Action<string>?           ProfileChanged;
        public event Action<IModInfo, string>? ModInstalled;

        public void SetLoadOrder(IEnumerable<IModInfo> ordered) { }
        public void ChangeTogether(Action change) => change();
        public System.Threading.Tasks.Task RescanModsAsync() => System.Threading.Tasks.Task.CompletedTask;
        public System.Threading.Tasks.Task<bool> RemoveModsAsync(IReadOnlyList<IModInfo> mods) => System.Threading.Tasks.Task.FromResult(false);
        public void RequestInstallMod(string archivePath) { }
        public void RequestInstallMod(string archivePath, FomodPreset? fomodPreset) { }
        public void SetInstallFolderHint(string? existingFolderPath) { }
        public void SetActiveDownloadCheck(Func<bool> check) { }
        public void SetModNameSuggester(Func<string, string?> suggest) { }
    }
}
