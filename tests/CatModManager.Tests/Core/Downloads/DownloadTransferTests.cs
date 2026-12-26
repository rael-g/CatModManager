using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Downloads;

[Integration]
public sealed class DownloadTransferTests : IDisposable
{
    private readonly TempPathService _paths = new();
    private readonly LocalServer _server = new();
    private readonly HttpClient _http = new();
    private readonly FakeGameService _games = new();
    private readonly FakeSource _source = new();
    private readonly FakeDownloadHost _host = new();
    private readonly MemoryDownloadStore _store = new();
    private readonly string _folder;
    private readonly DownloadService _service;

    public DownloadTransferTests()
    {
        _folder = Path.Combine(_paths.BaseDataPath, "game", "downloads");
        _host.OpenGameId = _games.Add("game", _folder);
        Serve(reference => reference + ".zip");
        _service = Start();
    }

    private DownloadService Start()
    {
        var service = new DownloadService(_store, new UncontestedLock(), _games, DownloadFakes.Supports(), [_source], _host,
            new MockLogService(), new SystemClock(), new FileTransfer(_http));
        service.GamesLoaded();
        return service;
    }

    private void Serve(Func<string, string> fileName) =>
        _source.Answer = r => Task.FromResult<DownloadAnswer>(
            new DownloadAnswer.Ready(_server.Url(r.Reference), fileName(r.Reference))
            {
                Name = "Name " + r.Reference, Version = "1.0", Group = "Armour",
            });

    private Task Ask(params string[] references) =>
        _service.Enqueue(references.Select(r => new DownloadRequest("fake", r)).ToList());

    private string[] Files() => Directory.Exists(_folder)
        ? Directory.GetFiles(_folder).Select(Path.GetFileName).Order().ToArray()!
        : [];

    [Fact]
    public async Task ACompleteFileTakesItsFinalName()
    {
        var completed = new List<DownloadItem>();
        _service.Completed += completed.Add;
        await Ask("a");
        await _server.At("a").Asked.Task;
        Assert.DoesNotContain("a.zip", Files());

        _server.At("a").Release();
        await _service.WhenIdle();

        Assert.Equal(["a.zip"], Files());
        var item = Assert.Single(completed);
        Assert.Equal((Path.Combine(_folder, "a.zip"), "Name a", "1.0", "Armour"),
                     (item.FilePath, item.Name, item.Version, item.Group));
    }

    [Fact]
    public async Task ACancelledTransferLeavesNoFileAndCanBeTriedAgain()
    {
        await Ask("a");
        await _server.At("a").Asked.Task;

        _service.Cancel(_service.Item("a").Id);
        await _service.WhenIdle();
        Assert.Empty(Files());

        _server.At("a").Release();
        _service.Retry(_service.Item("a").Id);
        await _service.WhenIdle();

        Assert.Equal(["a.zip"], Files());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABrokenOrRefusedTransferFailsAndLeavesNoFile(bool broken)
    {
        if (broken) _server.At("a").Break();
        else
        {
            _server.At("a").Status = 403;
            _server.At("a").Release();
        }

        await Ask("a");
        await _service.WhenIdle();

        Assert.Equal(DownloadState.Failed, _service.Item("a").State);
        Assert.Empty(Files());
    }

    [Fact]
    public async Task NeverMoreThanThreeTransfersAndTheOrderIsKept()
    {
        string[] references = ["a", "b", "c", "d", "e"];
        await Ask(references);
        await Task.WhenAll(references[..3].Select(r => _server.At(r).Asked.Task));

        Assert.Equal(["a", "b", "c"], _source.Resolved.Select(r => r.Reference).Order());
        Assert.Equal(DownloadState.Queued, _service.Item("d").State);

        _server.At("b").Release();
        await _server.At("d").Asked.Task;
        Assert.Equal(DownloadState.Queued, _service.Item("e").State);

        foreach (var r in references) _server.At(r).Release();
        await _service.WhenIdle();
        Assert.Equal(5, Files().Length);
    }

    [Fact]
    public async Task AClaimTakesTheNextFreeTransferAheadOfTheQueue()
    {
        _source.NeedsUser();
        await Ask("page");
        await _service.Reaches("page", DownloadState.WaitingForUser);
        Serve(reference => reference + ".zip");
        await _service.ReceiveLink("fake://page?key");
        await _service.Reaches("page", DownloadState.Running);
        await _server.At("page").Asked.Task;
        await Ask("a", "b", "c");

        Assert.Equal(DownloadState.Queued, _service.Item("c").State);

        foreach (var r in new[] { "page", "a", "b", "c" }) _server.At(r).Release();
        await _service.WhenIdle();
        Assert.Equal(4, Files().Length);
    }

    [Fact]
    public async Task WhatWasRunningComesBackInterruptedAndLeavesNoFile()
    {
        await LeftByAProcessThatDied();

        var again = Start();

        Assert.Equal(DownloadState.Interrupted, again.Item("a").State);
        Assert.Empty(Files());
    }

    [Fact]
    public async Task AnUnfinishedFileThatCouldNotBeDeletedIsDeletedAtALaterStart()
    {
        var part = await LeftByAProcessThatDied();

        using (new Stuck(part))
            Assert.Equal(DownloadState.Interrupted, Start().Item("a").State);
        Assert.NotEmpty(Files());
        Start();

        Assert.Empty(Files());
    }

    /// <summary>The list and the unfinished file as a process killed during a transfer leaves them.</summary>
    /// <returns>The unfinished file.</returns>
    private async Task<string> LeftByAProcessThatDied()
    {
        var halfWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.Changed += item => { if (item.Progress > 0) halfWritten.TrySetResult(); };
        await Ask("a");
        await halfWritten.Task;
        var part = Path.Combine(_folder, Assert.Single(Files()));

        await _service.Shutdown();
        _store.Records.Values.Single().State = DownloadState.Running;
        await File.WriteAllTextAsync(part, "half");
        return part;
    }

    [Fact]
    public async Task AHostileNameStaysInsideTheDownloadsFolder()
    {
        Serve(_ => "../../escape.zip");
        _server.At("a").Release();

        await Ask("a");
        await _service.WhenIdle();

        Assert.Equal(["escape.zip"], Files());
    }

    [Fact]
    public async Task ANameTakenByAnotherItemGainsANumberAndTheSameItemWritesOverItsOwn()
    {
        Serve(_ => "mod.zip");
        _server.At("a").Release();
        _server.At("b").Release();

        await Ask("a", "b");
        await _service.WhenIdle();
        await Ask("a");
        await _service.WhenIdle();

        Assert.Equal(["mod (2).zip", "mod.zip"], Files());
    }

    [Fact]
    public async Task ATransferredFileIsNotReadAgainForItsHashes()
    {
        var packages = new PackageHasher(new AppDatabase(_paths));
        var service = new DownloadService(_store, new UncontestedLock(), _games, DownloadFakes.Supports(), [_source],
            _host, new MockLogService(), new SystemClock(), new FileTransfer(_http), packages);
        service.GamesLoaded();
        _server.At("a").Release();
        await service.Enqueue([new DownloadRequest("fake", "a")]);
        await service.WhenIdle();

        var path = service.Item("a").FilePath!;
        var written = File.GetLastWriteTimeUtc(path);
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, new byte[bytes.Length]);
        File.SetLastWriteTimeUtc(path, written);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), (await packages.IdentifyAsync(path)).Sha256);
    }

    [Fact]
    public async Task InstallHandsOverTheChoicesTheNameAndTheFolder()
    {
        var choices = new InstallerChoices("fake", "what was chosen");
        _source.Folder = "/mods/Old";
        _server.At("a").Release();
        await _service.Enqueue([new DownloadRequest("fake", "a") { Name = "Mine", Choices = choices }]);
        await _service.WhenIdle();

        await _service.Install(_service.Item("a").Id);

        var request = Assert.Single(_host.Installed);
        Assert.Equal(("Mine", "1.0", "Armour", "/mods/Old"),
                     (request.Name, request.Version, request.Group, request.FolderToUpdate));
        Assert.Equal(choices, request.Choices);
        Assert.Equal(new ModOrigin("fake", "a"), request.Origin);
        Assert.Equal(new ModOrigin("fake", "a"), _service.Describe(request.Path)!.Origin);
        Assert.Equal("Mine", _service.Describe(request.Path)!.Name);
    }

    [Fact]
    public async Task AnAdoptedFileGoesToTheGameWhoseFolderHoldsIt()
    {
        var other = Path.Combine(_paths.BaseDataPath, "other");
        var id = _games.Add("other", other);
        Directory.CreateDirectory(other);
        var file = Path.Combine(other, "old.zip");
        File.WriteAllText(file, "old");

        await _service.Adopt([new AdoptedDownload(new DownloadRequest("fake", "1"), file)]);

        var item = _service.Item("1");
        Assert.Equal((id, DownloadState.Completed, file), (item.GameId, item.State, item.FilePath));
    }

    public void Dispose()
    {
        _server.Dispose();
        _http.Dispose();
        _paths.Dispose();
    }
}
