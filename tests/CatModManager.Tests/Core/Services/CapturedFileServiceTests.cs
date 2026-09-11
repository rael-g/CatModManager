using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Capturing is a holding answer — the file is out of the game folder and is not yet anything. These
/// are the two ways out of the holding pen: become a mod, or go back where it came from.
/// </summary>
[Integration]
public class CapturedFileServiceTests : IDisposable
{
    private readonly string              _dir;
    private readonly string              _capture;
    private readonly string              _mods;
    private readonly string              _game;
    private readonly FakeDecisionMemory  _memory = new();
    private readonly CapturedFileService _service;

    public CapturedFileServiceTests()
    {
        _dir     = Path.Combine(Path.GetTempPath(), "CMM_Captured_" + Guid.NewGuid().ToString("N"));
        _mods    = Path.Combine(_dir, "mods");
        _capture = Path.Combine(_mods, "[overwrite] Default — data");
        _game    = Path.Combine(_dir, "game", "Data");

        Directory.CreateDirectory(_capture);
        Directory.CreateDirectory(_game);

        _service = new CapturedFileService(_memory, new MockLogService());
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string Captured(string relPath, string content = "x")
    {
        var full = Path.Combine(_capture, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    // ── Promote ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The path below the mod root is the path below the mount point, which is what makes the new
    /// mod deploy the file exactly where it was taken from.
    /// </summary>
    [Fact]
    public async Task APromotedFileKeepsThePathItWasCapturedAt()
    {
        Captured(Path.Combine("SKSE", "Plugins", "enb.ini"));

        var result = await _service.PromoteAsync(
            _capture, "SKSE/Plugins/enb.ini", _mods, "ENB settings");

        Assert.True(result.IsSuccess);
        Assert.True(File.Exists(Path.Combine(_mods, "ENB settings", "SKSE", "Plugins", "enb.ini")));
        Assert.False(File.Exists(Path.Combine(_capture, "SKSE", "Plugins", "enb.ini")));
    }

    [Fact]
    public async Task AWholeFolderCanBePromotedAtOnce()
    {
        Captured(Path.Combine("enbcache", "a.bin"));
        Captured(Path.Combine("enbcache", "b.bin"));

        var result = await _service.PromoteAsync(_capture, "enbcache", _mods, "ENB cache");

        Assert.True(result.IsSuccess);
        Assert.True(File.Exists(Path.Combine(_mods, "ENB cache", "enbcache", "b.bin")));
        Assert.False(Directory.Exists(Path.Combine(_capture, "enbcache")));
    }

    /// <summary>
    /// Merging into an existing mod would put files the user never reviewed inside one they trust.
    /// </summary>
    [Fact]
    public async Task ItRefusesAModNameThatIsAlreadyTaken()
    {
        Directory.CreateDirectory(Path.Combine(_mods, "SkyUI"));
        Captured("skyui.ini");

        var result = await _service.PromoteAsync(_capture, "skyui.ini", _mods, "SkyUI");

        Assert.False(result.IsSuccess);
        Assert.True(File.Exists(Path.Combine(_capture, "skyui.ini")));
    }

    /// <summary>
    /// The relative path comes off a screen the user navigates. Nothing it can name reaches outside
    /// the folder it is relative to.
    /// </summary>
    [Fact]
    public async Task NothingOutsideTheCaptureFolderCanBeReachedThroughIt()
    {
        var result = await _service.PromoteAsync(_capture, "../../secrets.txt", _mods, "Loot");

        Assert.False(result.IsSuccess);
        Assert.False(Directory.Exists(Path.Combine(_mods, "Loot")));
    }

    /// <summary>An empty branch left standing is the mess capturing was meant to clear.</summary>
    [Fact]
    public async Task TheBranchLeftEmptyByAPromotionIsTakenAway()
    {
        Captured(Path.Combine("SKSE", "Plugins", "enb.ini"));

        await _service.PromoteAsync(_capture, "SKSE/Plugins/enb.ini", _mods, "ENB settings");

        Assert.False(Directory.Exists(Path.Combine(_capture, "SKSE")));
        Assert.True(Directory.Exists(_capture));
    }

    // ── Return to origin ──────────────────────────────────────────────────────

    [Fact]
    public async Task AReturnedFileLandsWhereItWasCapturedFrom()
    {
        Captured(Path.Combine("SKSE", "Plugins", "enb.ini"), "settings");

        var result = await _service.ReturnToOriginAsync(7, _capture, "SKSE/Plugins/enb.ini", _game);

        Assert.True(result.IsSuccess);
        Assert.Equal("settings", File.ReadAllText(Path.Combine(_game, "SKSE", "Plugins", "enb.ini")));
        Assert.False(File.Exists(Path.Combine(_capture, "SKSE", "Plugins", "enb.ini")));
    }

    /// <summary>
    /// The rule is what took the file out in the first place. Left standing, the next unmount takes
    /// it straight back and the return reads as having done nothing.
    /// </summary>
    [Fact]
    public async Task ReturningAFileForgetsTheRuleThatCapturedIt()
    {
        Captured("d3d11.log");

        await _service.ReturnToOriginAsync(7, _capture, "d3d11.log", _game);

        Assert.Equal((7L, "d3d11.log"), _memory.Forgotten);
    }

    /// <summary>
    /// Whatever is sitting there now is either the game's or a mount in progress. Neither is this
    /// file, and overwriting it is how an installation breaks weeks later.
    /// </summary>
    [Fact]
    public async Task ItRefusesToOverwriteWhatIsAlreadyInTheGameFolder()
    {
        Captured("d3d11.log", "captured");
        File.WriteAllText(Path.Combine(_game, "d3d11.log"), "whatever is there now");

        var result = await _service.ReturnToOriginAsync(7, _capture, "d3d11.log", _game);

        Assert.False(result.IsSuccess);
        Assert.Equal("whatever is there now", File.ReadAllText(Path.Combine(_game, "d3d11.log")));
        Assert.True(File.Exists(Path.Combine(_capture, "d3d11.log")));
        Assert.Null(_memory.Forgotten);
    }

    [Fact]
    public async Task AFileThatIsNoLongerThereIsNotAFailureToReport()
    {
        var result = await _service.ReturnToOriginAsync(7, _capture, "gone.log", _game);

        Assert.False(result.IsSuccess);
        Assert.Null(_memory.Forgotten);
    }

    private sealed class FakeDecisionMemory : IFileDecisionMemory
    {
        public (long, string)? Forgotten { get; private set; }

        public Task<FileDecisionSet> LoadAsync(long gameId) => Task.FromResult(new FileDecisionSet([]));
        public Task RememberAsync(long gameId, string relPath, FileDisposition disposition) => Task.CompletedTask;

        public Task ForgetAsync(long gameId, string relPath)
        {
            Forgotten = (gameId, relPath);
            return Task.CompletedTask;
        }
    }
}
