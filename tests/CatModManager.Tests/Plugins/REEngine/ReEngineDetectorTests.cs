using CatModManager.Tests.Support;
using System;
using System.IO;
using CmmPlugin.REEngine.Services;
using Xunit;

namespace CatModManager.Tests.Plugins.REEngine;

/// <summary>
/// Which game the RE Engine plugin thinks it is looking at.
///
/// The configured executable is not always the game. A profile that launches through a wrapper —
/// a script, a launcher, a bare command with no directory — has an executable path that matches
/// nothing, and every feature of the plugin is gated on this answer.
/// </summary>
[Integration]
public class ReEngineDetectorTests : IDisposable
{
    private readonly string _gameDir = Path.Combine(Path.GetTempPath(), "CMM_REEngine_" + Guid.NewGuid().ToString("N"));

    public ReEngineDetectorTests() => Directory.CreateDirectory(_gameDir);

    public void Dispose() { try { Directory.Delete(_gameDir, true); } catch { } }

    private string Install(string exeName)
    {
        var path = Path.Combine(_gameDir, exeName);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void TheConfiguredExecutableNamesTheGame()
    {
        var game = ReEngineDetector.Detect(Install("re4.exe"));

        Assert.Equal("re4r", game?.GameId);
    }

    [Fact]
    public void AGameLaunchedThroughAWrapperIsFoundByItsInstallFolder()
    {
        Install("MonsterHunterWilds.exe");

        var game = ReEngineDetector.Detect("/usr/bin/some-launcher.sh", _gameDir);

        Assert.Equal("mh_wilds", game?.GameId);
    }

    /// <summary>
    /// A command with no directory part at all — the case where falling back to the executable's
    /// own folder has nothing to fall back to.
    /// </summary>
    [Fact]
    public void ABareCommandStillResolvesThroughTheInstallFolder()
    {
        Install("DD2.exe");

        Assert.Equal("dd2", ReEngineDetector.Detect("run-game", _gameDir)?.GameId);
    }

    /// <summary>
    /// Without a configured install folder the executable's own directory is the last resort, so a
    /// launcher sitting next to the game is still recognised.
    /// </summary>
    [Fact]
    public void TheExecutableSiblingFolderIsTheLastResort()
    {
        Install("re8.exe");

        var game = ReEngineDetector.Detect(Path.Combine(_gameDir, "launcher.exe"));

        Assert.Equal("re_village", game?.GameId);
    }

    /// <summary>
    /// Capcom ships a new RE Engine title and the plugin has never heard of it. Everything the
    /// plugin does works on loose files, so the game is recognised by the archive the engine always
    /// ships, and waiting for a release to add a name to a list is not a cost the user should pay.
    /// </summary>
    [Fact]
    public void AnUnknownTitleIsStillAnReEngineGame()
    {
        File.WriteAllText(Path.Combine(_gameDir, "re_chunk_000.pak"), "");

        var game = ReEngineDetector.Detect(Install("re10.exe"), _gameDir);

        Assert.NotNull(game);
        Assert.Equal("re10", game.DisplayName);
    }

    /// <summary>
    /// Nothing is known about REFramework on a title nobody has looked at, and null says exactly
    /// that. Street Fighter 6 is the reason it cannot be assumed: there the answer is a real no.
    /// </summary>
    [Fact]
    public void AnUnknownTitleClaimsNothingAboutReFramework()
    {
        File.WriteAllText(Path.Combine(_gameDir, "re_chunk_000.pak"), "");

        Assert.Null(ReEngineDetector.Detect(Install("re10.exe"), _gameDir)?.HasReFrameworkSupport);
        Assert.False(ReEngineDetector.Detect(Install("StreetFighter6.exe"))?.HasReFrameworkSupport);
    }

    /// <summary>
    /// Resident Evil Revelations 2 is MT Framework, not RE Engine, and shares the series name with
    /// half the table. Detecting by the engine's own archive is what tells them apart.
    /// </summary>
    [Fact]
    public void AGameFromAnotherEngineIsNotDetected()
    {
        Install("rerev2.exe");
        Directory.CreateDirectory(Path.Combine(_gameDir, "nativePCNext"));

        Assert.Null(ReEngineDetector.Detect(Path.Combine(_gameDir, "rerev2.exe"), _gameDir));
    }

    [Fact]
    public void AFolderWithNoKnownGameDetectsNothing()
    {
        Assert.Null(ReEngineDetector.Detect("/usr/bin/some-launcher.sh", _gameDir));
    }

    [Fact]
    public void NothingConfiguredDetectsNothing()
    {
        Assert.Null(ReEngineDetector.Detect(null, null));
    }
}
