using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// Carrying out what was decided earlier, on files that are really there.
///
/// It moves files without asking again, so what it must never do is act on a path nobody answered
/// for.
/// </summary>
[Integration]
public class DispositionApplierTests : IDisposable
{
    private readonly string _dir;
    private readonly string _game;
    private readonly string _capture;

    private readonly AppDatabase              _db;
    private readonly SqliteFileDecisionMemory _memory;
    private readonly DispositionApplier       _applier;
    private readonly List<string>             _logged = [];
    private readonly long                     _gameId;

    public DispositionApplierTests()
    {
        _dir     = Path.Combine(Path.GetTempPath(), "CMM_Apply_" + Guid.NewGuid().ToString("N"));
        _game    = Path.Combine(_dir, "game");
        _capture = Path.Combine(_dir, "overwrite");
        Directory.CreateDirectory(_game);

        _db     = new AppDatabase(new MockCatPathService(_dir));
        _memory = new SqliteFileDecisionMemory(_db);

        var log = new MockLogService();
        log.OnLog += e => _logged.Add(e.Text);
        _applier = new DispositionApplier(_memory, log);

        _gameId = new SqliteGameService(_db).SaveGameAsync(new Game
        {
            DisplayName        = "Skyrim",
            BaseDataPath       = _game,
            GameExecutablePath = Path.Combine(_game, "game.exe"),
        }).GetAwaiter().GetResult();
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task APathNobodyAnsweredForIsLeftAloneAndHandedBack()
    {
        var file = Write("d3d11.log", "chatter");

        var outcome = await Apply(("d3d11.log", 7));

        Assert.True(File.Exists(file));
        Assert.Equal("d3d11.log", Assert.Single(outcome.Undecided).RelPath);
    }

    /// <summary>
    /// Deleting was an answer once, and a database written back then still holds rows saying so.
    /// An answer that is no longer offered reads as no answer at all: the file stays, and is put in
    /// front of the user again.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatNoLongerExistsLeavesTheFileAlone()
    {
        var file = Write("d3d11.log", "chatter");
        RememberRaw("d3d11.log", "Discard");

        var outcome = await Apply(("d3d11.log", 7));

        Assert.True(File.Exists(file));
        Assert.Equal("d3d11.log", Assert.Single(outcome.Undecided).RelPath);
    }

    [Fact]
    public async Task CaptureMovesTheFileOutKeepingWhereItSat()
    {
        Write(Path.Combine("enbcache", "a.bin"), "cache");
        await _memory.RememberAsync(_gameId, "enbcache", FileDisposition.Capture);

        var outcome = await Apply((Path.Combine("enbcache", "a.bin"), 5));

        Assert.Equal(1, outcome.Captured);
        Assert.False(File.Exists(Path.Combine(_game, "enbcache", "a.bin")));
        Assert.Equal("cache", File.ReadAllText(Path.Combine(_capture, "enbcache", "a.bin")));
    }

    /// <summary>
    /// Ignore is a promotion to file of the game, not an errand. Nothing happens to the file, which
    /// is exactly the point — and it stops being asked about.
    /// </summary>
    [Fact]
    public async Task IgnoreLeavesTheFileWhereItIsAndStopsAskingAboutIt()
    {
        var file = Write("Update.esm", "shipped later");
        await _memory.RememberAsync(_gameId, "Update.esm", FileDisposition.Ignore);

        var outcome = await Apply(("Update.esm", 13));

        Assert.True(File.Exists(file));
        Assert.Equal(1, outcome.Ignored);
        Assert.Empty(outcome.Undecided);
    }

    /// <summary>
    /// A decision on a folder answers for what turns up inside it later. That is the whole reason
    /// decisions are inherited rather than recorded one per file.
    /// </summary>
    [Fact]
    public async Task AFolderAnsweredOnceCoversTheFileThatShowedUpToday()
    {
        Write(Path.Combine("enbcache", "brand_new.bin"), "x");
        await _memory.RememberAsync(_gameId, "enbcache", FileDisposition.Capture);

        var outcome = await Apply((Path.Combine("enbcache", "brand_new.bin"), 1));

        Assert.Equal(1, outcome.Captured);
        Assert.Empty(outcome.Undecided);
    }

    /// <summary>
    /// A game folder left holding the skeleton of an emptied cache is the mess this was meant to
    /// clear. The mount point itself is not a candidate, however empty it gets.
    /// </summary>
    [Fact]
    public async Task TheFoldersEmptiedByTheWorkGoWithIt()
    {
        Write(Path.Combine("enbcache", "deep", "a.bin"), "x");
        await _memory.RememberAsync(_gameId, "enbcache", FileDisposition.Capture);

        await Apply((Path.Combine("enbcache", "deep", "a.bin"), 1));

        Assert.False(Directory.Exists(Path.Combine(_game, "enbcache")));
        Assert.True(Directory.Exists(_game));
    }

    [Fact]
    public async Task AFolderThatStillHoldsSomethingStays()
    {
        Write(Path.Combine("enbcache", "a.bin"), "x");
        Write(Path.Combine("enbcache", "keep.bin"), "x");
        await _memory.RememberAsync(_gameId, "enbcache/a.bin", FileDisposition.Capture);

        await Apply((Path.Combine("enbcache", "a.bin"), 1));

        Assert.True(File.Exists(Path.Combine(_game, "enbcache", "keep.bin")));
    }

    /// <summary>
    /// A file the game still holds open cannot be moved, and the count has to say so — reporting a
    /// capture that did not happen is how a user stops trusting the log.
    /// </summary>
    [Fact]
    public async Task AFileThatCannotBeActedOnIsNotCountedAsActedOn()
    {
        await _memory.RememberAsync(_gameId, "gone.log", FileDisposition.Capture);

        var outcome = await Apply(("gone.log", 1));

        Assert.Equal(0, outcome.Captured);
        Assert.Equal(0, outcome.NotCaptured);
        Assert.Empty(outcome.Undecided);
        Assert.Contains(_logged, l => l.Contains("Could not capture"));
    }

    [Fact]
    public async Task AFileThatCouldNotBeCapturedIsPutUpForReviewAndTheRestAreStillCaptured()
    {
        var stuck = Write(Path.Combine("cache", "stuck.bin"), "x");
        Write(Path.Combine("cache", "moves.bin"), "y");
        Directory.CreateDirectory(Path.Combine(_capture, "cache", "stuck.bin"));
        await _memory.RememberAsync(_gameId, "cache", FileDisposition.Capture);

        var outcome = await Apply((Path.Combine("cache", "stuck.bin"), 1), (Path.Combine("cache", "moves.bin"), 1));

        Assert.Equal(1, outcome.Captured);
        Assert.Equal(1, outcome.NotCaptured);
        Assert.Equal(Path.Combine("cache", "stuck.bin"), Assert.Single(outcome.Undecided).RelPath);
        Assert.Equal("x", File.ReadAllText(stuck));
    }

    /// <summary>
    /// Capture with nowhere to capture to. The file stays put, which is the only honest thing to do
    /// with it — and it comes back pending: what is handed back is what gets saved as still open,
    /// so a file struck off here is never offered to the pass that does know the folder.
    /// </summary>
    [Fact]
    public async Task CaptureWithNoFolderToCaptureIntoLeavesTheFilePending()
    {
        var file = Write(Path.Combine("enbcache", "a.bin"), "cache");
        await _memory.RememberAsync(_gameId, "enbcache", FileDisposition.Capture);

        var appeared = new List<AppearedFile> { new(Path.Combine("enbcache", "a.bin"), 5) };
        var outcome  = await _applier.ApplyAsync(_gameId, _game, "", appeared);

        Assert.True(File.Exists(file));
        Assert.Equal(0, outcome.Captured);
        Assert.Equal(1, outcome.NotCaptured);
        Assert.Equal(Path.Combine("enbcache", "a.bin"), Assert.Single(outcome.Undecided).RelPath);
    }

    /// <summary>
    /// One folder rule answers for everything that ever lands in the folder, so a survey that is
    /// wrong about what appeared is carried out in full and without a word. Past a point, the rule
    /// is being asked to do something no session's leavings look like.
    /// </summary>
    [Fact]
    public async Task ARuleIsNotTrustedToMoveMoreThanASessionCouldHaveLeft()
    {
        await _memory.RememberAsync(_gameId, "SKSE", FileDisposition.Capture);

        var files = new (string, long)[DispositionApplier.SilentCaptureLimit + 1];
        for (int i = 0; i < files.Length; i++)
        {
            var rel = Path.Combine("SKSE", $"{i}.dll");
            Write(rel, "x");
            files[i] = (rel, 1);
        }

        var outcome = await Apply(files);

        Assert.Equal(0, outcome.Captured);
        Assert.Equal(files.Length, outcome.Undecided.Count);
        Assert.True(File.Exists(Path.Combine(_game, "SKSE", "0.dll")));
    }

    [Fact]
    public async Task WhatOneSessionCouldHaveLeftIsStillCarriedOut()
    {
        await _memory.RememberAsync(_gameId, "SKSE", FileDisposition.Capture);

        var files = new (string, long)[DispositionApplier.SilentCaptureLimit];
        for (int i = 0; i < files.Length; i++)
        {
            var rel = Path.Combine("SKSE", $"{i}.dll");
            Write(rel, "x");
            files[i] = (rel, 1);
        }

        var outcome = await Apply(files);

        Assert.Equal(files.Length, outcome.Captured);
        Assert.Empty(outcome.Undecided);
    }

    private Task<DispositionOutcome> Apply(params (string Path, long Size)[] files)
    {
        var appeared = new List<AppearedFile>();
        foreach (var (path, size) in files) appeared.Add(new AppearedFile(path, size));

        return _applier.ApplyAsync(_gameId, _game, _capture, appeared);
    }

    /// <summary>Writes an answer the enum cannot express, which is what an older database holds.</summary>
    private void RememberRaw(string relPath, string disposition)
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, """
            INSERT INTO file_decisions (game_id, rel_path, disposition, decided_at)
            VALUES (@game, @path, @disposition, @at)
            """,
            ("@game", _gameId), ("@path", relPath),
            ("@disposition", disposition), ("@at", DateTime.UtcNow.ToString("O")));
    }

    private string Write(string relPath, string content)
    {
        var full = Path.Combine(_game, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }
}
