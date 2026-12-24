using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using Avalonia.Headless.XUnit;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>Install, mount, play, unmount: the game folder ends as it started.</summary>
[Integration]
public sealed class WholeCycleTests : IDisposable
{
    private const string FolderVariable = "CMM_CYCLE_FOLDER";
    private const string MountedMarker = "mounted";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(180);

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Cycle_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task TheGameFolderComesBackAsItWas()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        var before = rig.Snapshot();
        await rig.InstallModsAsync();

        await rig.MountAsync(winner: CycleRig.FolderModName);
        AssertMounted(rig, "water from the folder");
        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);
        Assert.Equal(before, rig.Snapshot());

        await rig.MountAsync(winner: CycleRig.ArchiveModName);
        AssertMounted(rig, "water from the archive");
        Play(rig);
        Assert.True((await rig.Vfs.UnmountAsync()).IsSuccess);

        await AssertGivenBackAsync(rig, before);
    }

    [AvaloniaFact]
    public async Task ASecondStartRecoversWhatAKilledProcessLeftMounted()
    {
        var rig = new CycleRig(_root);
        await rig.CreateGameAsync();
        var before = rig.Snapshot();
        await rig.InstallModsAsync();

        await KillWhileMountedAsync();
        AssertMounted(rig, "water from the archive");
        Play(rig);

        var secondStart = new CycleRig(_root);
        Assert.NotEmpty(secondStart.Vfs.AdoptExistingMounts());
        Assert.True((await secondStart.Vfs.UnmountAsync()).IsSuccess);

        await AssertGivenBackAsync(secondStart, before);
    }

    /// <summary>The process <see cref="KillWhileMountedAsync"/> starts; it never ends by itself.</summary>
    [Fact(Explicit = true)]
    public async Task MountsAndWaitsToBeKilled()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        if (folder == null) return;

        await new CycleRig(folder).MountAsync(winner: CycleRig.ArchiveModName);
        File.WriteAllText(Path.Combine(folder, MountedMarker), "");
        Thread.Sleep(Patience);
    }

    private static void AssertMounted(CycleRig rig, string water)
    {
        Assert.Equal(water, File.ReadAllText(Path.Combine(rig.Data, CycleRig.Disputed)));
        Assert.Equal("original content", File.ReadAllText(Path.Combine(rig.Data, "vanilla.esm")));
        Assert.True(File.Exists(Path.Combine(rig.Data, "overhaul.esp")));
        Assert.True(File.Exists(Path.Combine(rig.Data, "better", "better.esp")));
    }

    private static void Play(CycleRig rig)
    {
        CycleRig.Write(Path.Combine(rig.Data, "Saves", "first.sav"), "a save");
        CycleRig.Write(Path.Combine(rig.Data, "shader.cache"), "shaders");
        File.WriteAllText(Path.Combine(rig.Data, "game.ini"), "settings the player changed");
        File.WriteAllText(Path.Combine(rig.Data, CycleRig.Disputed), "water the game rewrote");
    }

    private static async Task AssertGivenBackAsync(
        CycleRig rig, System.Collections.Generic.SortedDictionary<string, string> before)
    {
        Assert.Contains(rig.Vfs.PendingReview.SelectMany(m => m.Appeared),
                        f => f.RelPath.EndsWith("first.sav", StringComparison.Ordinal));

        Assert.DoesNotContain(rig.Vfs.PendingReview.SelectMany(m => m.Appeared),
                              f => f.RelPath == "game.ini");

        await rig.Decisions.RememberAsync(CycleRig.GameId, "Saves", FileDisposition.Capture);
        await rig.Decisions.RememberAsync(CycleRig.GameId, "shader.cache", FileDisposition.Ignore);
        await rig.Vfs.ApplyPendingAsync(CycleRig.GameId);

        Assert.Equal([], rig.Vfs.PendingReview.SelectMany(m => m.Appeared).Select(f => f.RelPath));
        Assert.False(rig.Vfs.IsMounted);

        var after = rig.Snapshot();
        var leftInTheGame = new[] { "Data/shader.cache", "Data/game.ini" };
        Assert.Equal(
            before.Where(e => !leftInTheGame.Contains(e.Key)),
            after.Where(e => !leftInTheGame.Contains(e.Key)));
        Assert.Equal("shaders", File.ReadAllText(Path.Combine(rig.Data, "shader.cache")));
        Assert.Equal("settings the player changed", File.ReadAllText(Path.Combine(rig.Data, "game.ini")));

        Assert.Equal("a save", File.ReadAllText(Path.Combine(rig.Capture, "Saves", "first.sav")));

        var winner = Path.Combine(rig.Mods, CycleRig.ArchiveModName, CycleRig.Disputed);
        Assert.Equal("water the game rewrote", File.ReadAllText(winner));
        if (OperatingSystem.IsLinux())
            Assert.Contains(rig.Vfs.EditedInPlace,
                            p => p.EndsWith("water.dds", StringComparison.Ordinal));
    }

    private async Task KillWhileMountedAsync()
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
                 {
                     typeof(WholeCycleTests).Assembly.Location,
                     "-method", $"{typeof(WholeCycleTests).FullName}.{nameof(MountsAndWaitsToBeKilled)}",
                     "-explicit", "only",
                 })
            start.ArgumentList.Add(argument);
        start.Environment[FolderVariable] = _root;

        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        try
        {
            var marker = Path.Combine(_root, MountedMarker);
            for (var waited = Stopwatch.StartNew(); !File.Exists(marker); await Task.Delay(20))
            {
                if (child.HasExited || waited.Elapsed > Patience)
                    Assert.Fail($"The child never mounted: {(child.HasExited ? await output + await errors : "timed out")}");
            }

            Assert.False(child.HasExited, "The child ended before it could be killed.");
        }
        finally
        {
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
        }
    }
}
