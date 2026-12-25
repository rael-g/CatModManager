using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Microsoft.Data.Sqlite;

namespace CatModManager.Tests.Core.Plugins;

[Integration]
public sealed class PluginSessionTests : IDisposable
{
    private const string Id = "Some.Plugin";

    private readonly TempPathService _paths = new();
    private readonly AppDatabase _database;
    private readonly List<string> _ran = [];
    private long _profile;

    private PluginStore _store;
    private PluginSession _session = null!;

    public PluginSessionTests()
    {
        _database = new AppDatabase(_paths);
        _store = NewProcess();
        Execute("INSERT INTO games (id, display_name) VALUES (1, 'Game'); INSERT INTO profiles (game_id, name) VALUES (1, 'P')");
        _profile = Convert.ToInt64(Scalar("SELECT id FROM profiles WHERE name = 'P'"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _paths.Dispose();
    }

    private sealed class Killed : Exception;

    private Action<string>? _armed;

    private PluginStore NewProcess(HostVersions? host = null) => _store = new PluginStore(_paths, _database, new MockLogService(), host)
    {
        Step = name => _armed?.Invoke(name),
    };

    private void Start(Action<PluginCandidate>? load = null, bool noPlugins = false, bool mayChange = true)
    {
        _ran.Clear();
        _session = new PluginSession(_store, new MockLogService());
        _session.Start(new PluginStartOptions([], noPlugins, mayChange), candidate =>
        {
            _ran.Add($"{candidate.Id} {candidate.Version}");
            load?.Invoke(candidate);
        });
    }

    private void Restart(Action<PluginCandidate>? load = null)
    {
        NewProcess();
        Start(load);
    }

    private void Install(string version, string id = Id) =>
        _store.Install(new TestPackage(id, version).Write(Path.Combine(_paths.BaseDataPath, "made")));

    private string InData(params string[] parts) => Path.Combine([_paths.BaseDataPath, .. parts]);

    private void Write(string value)
    {
        Directory.CreateDirectory(InData("plugins", Id));
        Directory.CreateDirectory(InData("settings"));
        File.WriteAllText(InData("plugins", Id, "own.db"), value);
        File.WriteAllText(InData("settings", Id + ".json"), value);
        new SqlitePluginDataStore(_database, new MockLogService()).Store(_profile, Id, "key", value);
    }

    private (string?, string?, string?) Data() => (
        File.Exists(InData("plugins", Id, "own.db")) ? File.ReadAllText(InData("plugins", Id, "own.db")) : null,
        File.Exists(InData("settings", Id + ".json")) ? File.ReadAllText(InData("settings", Id + ".json")) : null,
        (string?)Scalar($"SELECT value FROM plugin_profile_data WHERE plugin_id = '{Id}'"));

    private PluginRecord? Record() => _store.All().SingleOrDefault();

    private IEnumerable<string?> VersionsOnDisk() =>
        Directory.Exists(InData("installed-plugins", Id))
            ? Directory.GetDirectories(InData("installed-plugins", Id)).Select(Path.GetFileName).Order()
            : [];

    private void Execute(string sql)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private void InstalledAndRunOnce()
    {
        Install("1.0.0");
        Restart();
        Write("before");
    }

    private static Action<PluginCandidate> ChangesItsDataAndFails(PluginSessionTests world) => candidate =>
    {
        if (candidate.Version != "2.0.0") return;
        world.Write("changed");
        throw new InvalidOperationException("broken");
    };

    [Fact]
    public void AnInstalledPluginLoadsAndIsProven()
    {
        Install("1.0.0");
        Assert.Empty(_ran);

        Restart();

        Assert.Equal([$"{Id} 1.0.0"], _ran);
        Assert.Equal("1.0.0", Record()!.Proven);
        Assert.Equal("1.0.0", Assert.Single(_session.Loaded).Version);
    }

    [Fact]
    public void AnUpdateThatLoadsTakesTheOldVersionAndTheCopyAway()
    {
        InstalledAndRunOnce();
        Install("2.0.0");
        Assert.Equal(["1.0.0", "2.0.0"], VersionsOnDisk());

        Restart();

        Assert.Equal([$"{Id} 2.0.0"], _ran);
        Assert.Equal(["2.0.0"], VersionsOnDisk());
        Assert.False(Directory.Exists(InData("plugin-copies", Id)));
        Assert.Equal(("before", "before", "before"), Data());
    }

    [Fact]
    public void AnUpdateThatFailsAfterChangingItsDataGivesBackTheOldVersionWithTheDataOfBefore()
    {
        InstalledAndRunOnce();
        Install("2.0.0");

        Restart(ChangesItsDataAndFails(this));

        Assert.Equal([$"{Id} 2.0.0"], _ran);
        Assert.Empty(_session.Loaded);
        Assert.Equal("broken", Assert.Single(_session.Skipped).Reason);

        Restart(ChangesItsDataAndFails(this));

        Assert.Equal([$"{Id} 1.0.0"], _ran);
        Assert.Equal(("before", "before", "before"), Data());
        Assert.Equal(["1.0.0"], VersionsOnDisk());
        Assert.Equal(("1.0.0", "2.0.0", "broken"), (Record()!.Version, Record()!.FailedVersion, Record()!.FailedReason));
    }

    [Fact]
    public void DataTooLargeToCopyIsLeftAsItIs()
    {
        InstalledAndRunOnce();
        _store.MostDataToCopy = 2;
        Assert.True(_store.DataTooLargeToCopy(Id));
        Install("2.0.0");

        NewProcess().MostDataToCopy = 2;
        Start(ChangesItsDataAndFails(this));
        Restart();

        Assert.Equal(("changed", "before", "before"), Data());
    }

    [Fact]
    public void ALinkInTheDataFolderIsCopiedAsALinkAndNotFollowed()
    {
        InstalledAndRunOnce();
        var outside = InData("outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "save"), "kept");
        Directory.CreateSymbolicLink(InData("plugins", Id, "saves"), outside);
        Install("2.0.0");

        Restart(ChangesItsDataAndFails(this));
        Restart();

        Assert.Equal(outside, new DirectoryInfo(InData("plugins", Id, "saves")).LinkTarget);
        Assert.Equal("kept", File.ReadAllText(Path.Combine(outside, "save")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UninstallingTakesThePluginAwayAndItsDataOnlyWhenAsked(bool deleteData)
    {
        InstalledAndRunOnce();
        _store.Uninstall(Id, deleteData);
        Assert.Equal(["1.0.0"], VersionsOnDisk());

        Restart();

        Assert.Empty(_ran);
        Assert.Null(Record());
        Assert.False(Directory.Exists(InData("installed-plugins", Id)));
        Assert.Equal(deleteData ? (null, null, null) : ("before", "before", "before"), Data());
    }

    [Fact]
    public void APluginCmmDiedLoadingIsSkippedUntilTriedAgain()
    {
        Install("1.0.0");
        _armed = name =>
        {
            if (name == "load ran") throw new Killed();
        };
        Assert.Throws<Killed>(() => Restart());
        _armed = null;

        Restart();

        Assert.Empty(_ran);
        Assert.Equal(PluginSkip.Died, Assert.Single(_session.Skipped).Why);

        _store.TryAgain(Id);
        Restart();

        Assert.Single(_ran);
    }

    [Fact]
    public void AfterCmmChangesItsSdkAPluginMadeForTheOtherOneIsNotRunAndSaysSo()
    {
        InstalledAndRunOnce();

        NewProcess(HostVersions.OfThisApp() with { Sdk = new Version(0, 2, 0, 0) });
        Start();

        Assert.Empty(_ran);
        Assert.Equal("Made for SDK 0.1, this CMM has 0.2", Assert.Single(_session.List()).Reason);
    }

    [Fact]
    public void WhileMountedTheSameVersionsLoadWhateverWasChangedSince()
    {
        InstalledAndRunOnce();
        Install("1.0.0", "Other.Plugin");
        Restart();
        _session.RecordMounted();
        Execute("INSERT INTO mounts (mount_point, started_at) VALUES ('/game', '2026-01-01')");
        Install("2.0.0");
        _store.TurnOff(Id);
        _store.Uninstall("Other.Plugin", deleteData: true);

        Restart();

        Assert.Equal(["Other.Plugin 1.0.0", $"{Id} 1.0.0"], _ran);
        Assert.Null(_session.UnmountingGoesWithout());
        Assert.Equal(["1.0.0", "2.0.0"], VersionsOnDisk());

        Execute("DELETE FROM mounts");
        Restart();

        Assert.Empty(_ran);
        _store.TurnOn(Id);
        Restart();

        Assert.Equal([$"{Id} 2.0.0"], _ran);
        Assert.Equal(["2.0.0"], VersionsOnDisk());
    }

    [Fact]
    public void AMountedPluginThatNoLongerLoadsIsSaidBeforeUnmounting()
    {
        InstalledAndRunOnce();
        _session.RecordMounted();
        Execute("INSERT INTO mounts (mount_point, started_at) VALUES ('/game', '2026-01-01')");

        NewProcess();
        Start(_ => throw new InvalidOperationException("Made for SDK 0.1, this CMM has 0.2"));

        Assert.Contains($"{Id}: Made for SDK 0.1", _session.UnmountingGoesWithout());

        NewProcess();
        Start(noPlugins: true);

        Assert.Empty(_ran);
        Assert.Contains("--no-plugins", _session.UnmountingGoesWithout());
    }

    [Fact]
    public void ACopyNothingNeedsAnyMoreIsDeletedWhenNothingIsMounted()
    {
        InstalledAndRunOnce();
        Install("2.0.0");
        _armed = step =>
        {
            if (step == "recorded as loaded") throw new Killed();
        };
        Assert.Throws<Killed>(() => Restart());
        _armed = null;
        Execute("INSERT INTO mounts (mount_point, started_at) VALUES ('/game', '2026-01-01')");

        Restart();

        Assert.True(Directory.Exists(InData("plugin-copies", Id)));

        Execute("DELETE FROM mounts");
        Restart();

        Assert.False(Directory.Exists(InData("plugin-copies", Id)));
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM plugin_data_copies"));
    }

    [Fact]
    public void WhatWasMountedWithNoRecordOfPluginsIsUnmountedWithAWarningWhileNoneIsLoaded()
    {
        Execute("INSERT INTO mounts (mount_point, started_at) VALUES ('/game', '2026-01-01')");

        Start();

        Assert.Contains("goes without them", _session.UnmountingGoesWithout());

        _session.RecordMounted();

        Assert.Null(_session.UnmountingGoesWithout());
    }

    [Fact]
    public void ThereIsNoSuchWarningWithAPluginLoaded()
    {
        Install("1.0.0");
        Execute("INSERT INTO mounts (mount_point, started_at) VALUES ('/game', '2026-01-01')");

        Restart();

        Assert.Single(_session.Loaded);
        Assert.Null(_session.UnmountingGoesWithout());
    }

    [Fact]
    public void KilledWhileInstallingThereIsThePluginWholeOrNotAtAll() => KillingAtEveryStep(
        _ => { },
        world =>
        {
            world.NewProcess();
            world.Install("1.0.0");
        },
        (world, where) =>
        {
            world.Restart();

            Assert.True(world.Record() == null == (world._ran.Count == 0), where);
            Assert.True(world.VersionsOnDisk().Count() == world._ran.Count, where);
            Assert.False(Directory.Exists(world.InData("installed-plugins", ".staging")), where);
        });

    [Fact]
    public void KilledWhileUpdatingEndsOnOneVersionWithTheDataOfBefore() => KillingAtEveryStep(
        world =>
        {
            world.InstalledAndRunOnce();
            world.Install("2.0.0");
        },
        world => world.Restart(),
        (world, where) =>
        {
            world.Restart();
            if (world.Record()!.Died != null) world._store.TryAgain(Id);
            world.Restart();

            var version = world.Record()!.Version;
            Assert.True(world._ran.SequenceEqual([$"{Id} {version}"]), where);
            Assert.True(world.Record()!.Proven == version, where);
            Assert.True(world.VersionsOnDisk().SequenceEqual([version]), where);
            Assert.True(world.Data() == ("before", "before", "before"), where);
        });

    [Fact]
    public void KilledWhilePuttingBackAFailedUpdateTheDataOfBeforeStillComesBack() => KillingAtEveryStep(
        world =>
        {
            world.InstalledAndRunOnce();
            world.Install("2.0.0");
        },
        world =>
        {
            world.Restart(ChangesItsDataAndFails(world));
            world.Restart(ChangesItsDataAndFails(world));
        },
        (world, where) =>
        {
            world.Restart(ChangesItsDataAndFails(world));
            // Cut short while loading the old version, CMM cannot tell that the plugin did not do it.
            if (world.Record()!.Died != null) world._store.TryAgain(Id);
            world.Restart(ChangesItsDataAndFails(world));

            Assert.True(world._ran.SequenceEqual([$"{Id} 1.0.0"]), where);
            Assert.True(world.Record()!.Version == "1.0.0", where);
            Assert.True(world.VersionsOnDisk().SequenceEqual(["1.0.0"]), where);
            Assert.True(world.Data() == ("before", "before", "before"), where);
        });

    [Fact]
    public void KilledWhileUninstallingItStillGoesWithItsData() => KillingAtEveryStep(
        world =>
        {
            world.InstalledAndRunOnce();
            world._store.Uninstall(Id, deleteData: true);
        },
        world => world.Restart(),
        (world, where) =>
        {
            world.Restart();

            Assert.True(world.Record() == null, where);
            Assert.False(Directory.Exists(world.InData("installed-plugins", Id)), where);
            Assert.True(world.Data() == (null, null, null), where);
        });

    [Fact]
    public void ASecondInstanceChangesNothing()
    {
        InstalledAndRunOnce();
        Install("2.0.0");

        NewProcess();
        Start(mayChange: false);

        Assert.Empty(_ran);
        Assert.Equal(["1.0.0", "2.0.0"], VersionsOnDisk());
    }

    /// <summary>Runs the scenario once for every step it can be killed at, and checks what comes of it.</summary>
    private static void KillingAtEveryStep(
        Action<PluginSessionTests> prepare, Action<PluginSessionTests> run, Action<PluginSessionTests, string> check)
    {
        for (var kill = 1; ; kill++)
        {
            using var world = new PluginSessionTests();
            prepare(world);
            var steps = 0;
            string? killedAt = null;
            world._armed = name =>
            {
                if (++steps != kill) return;
                killedAt = name;
                throw new Killed();
            };

            try { run(world); }
            catch (Killed) { }

            world._armed = null;
            check(world, $"killed at step {kill}, '{killedAt}'");
            if (killedAt == null)
            {
                Assert.True(kill > 1, "Nothing to kill at.");
                return;
            }
        }
    }
}
