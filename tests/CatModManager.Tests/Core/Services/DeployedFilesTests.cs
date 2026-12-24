using System;
using System.Collections.Generic;
using System.IO;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>What the application writes into deployed files is recorded once per operation.</summary>
[Integration]
public sealed class DeployedFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-deployed-" + Path.GetRandomFileName());

    public DeployedFilesTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EverythingWrittenIsRecordedInOneGoWhenTheOperationEnds(bool fails)
    {
        var store = new Counting();
        var first = Deployed(store, "first");
        var second = Deployed(store, "second");

        void Operate()
        {
            using var writes = new DeployedFiles(store, new MockLogService()).Begin()!;
            using (writes.Writing(first)) File.WriteAllText(first, "new");
            using (writes.Writing(second)) File.WriteAllText(second, "new");
            Assert.Empty(store.Restamps);
            if (fails) throw new IOException("half way");
        }

        if (fails) Assert.Throws<IOException>(Operate);
        else Operate();

        Assert.Equal(2, Assert.Single(store.Restamps).Count);
    }

    [Fact]
    public void AnOperationThatWroteItsFilesDoesNotFailBecauseRecordingThemDid()
    {
        var store = new Counting { Fails = true };
        var path = Deployed(store, "first");
        var log = new MockLogService();
        var lines = new List<string>();
        log.OnLog += entry => lines.Add(entry.Text);

        using (var writes = new DeployedFiles(store, log).Begin()!)
        using (writes.Writing(path)) File.WriteAllText(path, "new");

        Assert.Contains("database is locked", Assert.Single(lines));
    }

    private string Deployed(Counting store, string name)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, "old");
        store.BeginMount(_root, DateTime.UtcNow);
        store.Save(_root, [new HardlinkStateEntry(name, path, null, FileFacts.Identity(path), DateTime.MinValue)]);
        return path;
    }

    private sealed class Counting : NullHardlinkStateStore
    {
        private readonly List<HardlinkStateEntry> _entries = [];
        public readonly List<IReadOnlyDictionary<string, DateTime>> Restamps = [];

        public bool Fails { get; init; }

        public override void Save(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries) =>
            _entries.AddRange(entries);
        public override IReadOnlyList<HardlinkStateEntry> Load(string? mountPoint) => _entries;
        public override IReadOnlyList<string> StartedMounts() => ["mount"];
        public override void Restamp(IReadOnlyDictionary<string, DateTime> changedAtByDestPath)
        {
            if (Fails) throw new IOException("database is locked");
            Restamps.Add(changedAtByDestPath);
        }
    }
}
