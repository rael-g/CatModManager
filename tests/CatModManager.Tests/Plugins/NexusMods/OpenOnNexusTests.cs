using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.NexusMods;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

/// <summary>
/// The address of a mod's page is not in the mod: it is the game domain and the mod id that the
/// tracking entry kept from the download. Without one there is no page to open, and offering the
/// action anyway would put a menu item there that can only fail.
/// </summary>
[Integration]
public class OpenOnNexusTests : IDisposable
{
    private readonly string _tempDir;
    private readonly NexusDatabase _db;
    private readonly NexusModTrackingService _tracking;
    private readonly NexusOpenPageAction _action;

    public OpenOnNexusTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "CMM_NexusOpen_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new NexusDatabase(_tempDir);
        _tracking = new NexusModTrackingService(_db);
        _action = new NexusOpenPageAction(_tracking, new MockPluginLogger());
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(_tempDir, true);
        }
    }

    [Fact]
    public void ItIsOfferedForATrackedModAndForNothingElse()
    {
        var tracked   = new StubMod(Path.Combine(_tempDir, "Tracked"));
        var installed = new StubMod(Path.Combine(_tempDir, "ByHand"));

        _tracking.Track(tracked.ModRootPath, 123, 456, "1.0", "skyrimspecialedition");

        Assert.True(_action.IsVisible([tracked]));
        Assert.False(_action.IsVisible([installed]));
        Assert.False(_action.IsVisible([]));
        Assert.False(_action.IsVisible([tracked, installed]));
    }

    [Fact]
    public async Task AnUntrackedModSaysSoInsteadOfOpeningNothing()
    {
        var message = await _action.ExecuteAsync([new StubMod(Path.Combine(_tempDir, "ByHand"))]);

        Assert.NotNull(message);
        Assert.Contains("No tracking entry", message);
    }

    private sealed class StubMod(string path) : IModInfo
    {
        public string Name        { get; set; } = Path.GetFileName(path);
        public string Version     { get; set; } = "1.0";
        public string Group    { get; set; } = "Uncategorized";
        public System.Collections.Generic.IReadOnlyList<string> Groups => [Group];
        public void JoinGroup(string group) { }
        public void LeaveGroup(string group) { }
        public string? MountPointId { get; set; }
        public bool IsOverwrite => false;
        public bool IsPinned => false;
        public string? MountPointDisplayName => null;
        public bool IsInstalling => false;
        public double InstallProgress => 0;
        public string? InstallError => null;
        public void CancelInstall() { }
        public void RenameGroup(string from, string to) { }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string ModRootPath => path;
        public bool   IsEnabled   { get; set; } = true;
        public int    Priority    => 0;
    }

    private sealed class MockPluginLogger : IPluginLogger
    {
        public void Log(string message) { }
        public void LogError(string message, Exception? ex = null) { }
    }
}
