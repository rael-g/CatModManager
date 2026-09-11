using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.VirtualFileSystem;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.VirtualFileSystem;

/// <summary>
/// Three ways the survey used to answer a question it had no business answering: by walking into
/// CMM's own folders, by counting a file it no longer owns as its own, and by forgetting what an
/// earlier session found and nobody answered.
/// </summary>
[Integration]
public class SurveyKnowsItsOwnFoldersTests : IDisposable
{
    private readonly string _dir;
    private readonly string _game;
    private readonly string _mods;

    private readonly MemoryHardlinkStateStore _store = new();
    private readonly List<string>             _log   = new();

    public SurveyKnowsItsOwnFoldersTests()
    {
        _dir  = Path.Combine(Path.GetTempPath(), "CMM_Survey_" + Guid.NewGuid().ToString("N"));
        _game = Path.Combine(_dir, "game");

        // Where it really lives: inside the game folder, which is the whole problem.
        _mods = Path.Combine(_game, "cmm", "mods");

        Directory.CreateDirectory(_mods);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private DateTime Now() => FileFacts.ClockOf(_game);

    /// <summary>
    /// The mod library lives inside the game folder by default, so a scan that does not know which
    /// folders are CMM's own offers every mod ever installed as a file somebody left behind — with
    /// "Discard all" one click away.
    /// </summary>
    [Fact]
    public void OurOwnModLibraryIsNotOfferedAsSomethingThatAppeared()
    {
        var since = Now();
        File.WriteAllText(Path.Combine(_mods, "SomeMod.esp"), "a mod in the library");
        File.WriteAllText(Path.Combine(_game, "tool.log"), "left by a tool");

        var found = MountSurvey.Run(
            [new RevertedMount(_game, since, 0, Ours: [Path.Combine(_game, "cmm")])],
            [], _log.Add);

        Assert.Equal("tool.log", Assert.Single(Assert.Single(found).Appeared).RelPath);
    }

    [Fact]
    public void WithoutBeingToldWhichFoldersAreOursTheLibraryIsReported()
    {
        var since = Now();
        File.WriteAllText(Path.Combine(_mods, "SomeMod.esp"), "a mod in the library");

        var found = MountSurvey.Run([new RevertedMount(_game, since, 0)], [], _log.Add);

        Assert.Contains(found.SelectMany(m => m.Appeared), f => f.RelPath.Contains("SomeMod.esp"));
    }

    /// <summary>
    /// A row left blank has to come back. Otherwise the file keeps its old timestamp, falls outside
    /// the next mount's window, and is silently treated as a file of the game — the outcome of
    /// "ignore" without anybody having chosen it.
    /// </summary>
    [Fact]
    public void WhatAnEarlierSessionLeftUnansweredIsAskedAboutAgain()
    {
        var leftover = Path.Combine(_game, "asked-last-time.log");
        File.WriteAllText(leftover, "written during an earlier session");

        // A mount starting now: the file is older than the window and no scan would find it.
        var found = MountSurvey.Run(
            [new RevertedMount(_game, Now().AddMinutes(1), 0,
                               StillUnanswered: [new AppearedFile("asked-last-time.log", 34)])],
            [], _log.Add);

        Assert.Equal("asked-last-time.log", Assert.Single(Assert.Single(found).Appeared).RelPath);
    }

    /// <summary>Asking about a file that is no longer there is noise, not diligence.</summary>
    [Fact]
    public void AnUnansweredFileTheGameHasSinceDeletedIsNotAskedAboutAgain()
    {
        var found = MountSurvey.Run(
            [new RevertedMount(_game, Now().AddMinutes(1), 0,
                               StillUnanswered: [new AppearedFile("gone.log", 10)])],
            [], _log.Add);

        Assert.Empty(found);
    }

    /// <summary>One file, one row: what is still on disk is not asked about twice.</summary>
    [Fact]
    public void AFileFoundNowAndCarriedForwardIsReportedOnce()
    {
        var since = Now();
        File.WriteAllText(Path.Combine(_game, "both.log"), "found now and last time");

        var found = MountSurvey.Run(
            [new RevertedMount(_game, since, 0, StillUnanswered: [new AppearedFile("both.log", 5)])],
            [], _log.Add);

        Assert.Single(Assert.Single(found).Appeared, f => f.RelPath == "both.log");
    }
}
