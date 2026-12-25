using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Core.Services;

[Integration]
public sealed class HalfFinishedMoveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CMM_Half_" + Guid.NewGuid().ToString("N"));
    private readonly IFileDecisionMemory _memory = Substitute.For<IFileDecisionMemory>();

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public async Task ACaptureOnAFullDiskKeepsTheEarlierCapture()
    {
        Write("game/a.bin", "new content");
        Write("capture/a.bin", "good capture");

        var outcome = await ApplyAsync(new CrossDeviceSteps { FillsUpAt = "a.bin" });

        Assert.Equal(1, outcome.NotCaptured);
        Assert.Equal("good capture", Read("capture/a.bin"));
        Assert.Equal("new content", Read("game/a.bin"));
    }

    [Fact]
    public async Task ACaptureThatCannotLeaveTheGameIsStillUpForReview()
    {
        Write("game/a.bin", "content");

        var outcome = await ApplyAsync(new CrossDeviceSteps { SourceCannotBeDeleted = true });

        Assert.Equal(0, outcome.Captured);
        Assert.Equal(1, outcome.CopiedOnly);
        Assert.Equal(1, outcome.NotCaptured);
        Assert.Equal("a.bin", Assert.Single(outcome.Undecided).RelPath);
        Assert.Equal("content", Read("capture/a.bin"));
    }

    [Fact]
    public async Task AReturnThatCannotLeaveTheCaptureFolderSaysSo()
    {
        Write("capture/a.bin", "content");
        var service = Captured(new CrossDeviceSteps { SourceCannotBeDeleted = true });

        var result = await service.ReturnToOriginAsync(1, At("capture"), "a.bin", At("game"));

        Assert.True(result.IsSuccess);
        Assert.Equal("'a.bin' could not be removed from the capture folder.", Assert.Single(result.Warnings));
        Assert.Equal("content", Read("game/a.bin"));
        await _memory.Received().ForgetAsync(1, "a.bin");
    }

    [Fact]
    public async Task APromotionThatCannotLeaveTheCaptureFolderSaysSo()
    {
        Write("capture/a.bin", "content");
        var service = Captured(new CrossDeviceSteps { SourceCannotBeDeleted = true });

        var result = await service.PromoteAsync(At("capture"), "a.bin", At("mods"), "a");

        Assert.True(result.IsSuccess);
        Assert.Equal("'a.bin' could not be removed from the capture folder.", Assert.Single(result.Warnings));
        Assert.Equal("content", Read("mods/a/a.bin"));
        Assert.Equal("content", Read("capture/a.bin"));
    }

    [Fact]
    public async Task APromotionOnAFullDiskMakesNoMod()
    {
        Write("capture/a.bin", "content");
        Directory.CreateDirectory(At("mods"));

        var result = await Captured(new CrossDeviceSteps { FillsUpAt = "a.bin" })
            .PromoteAsync(At("capture"), "a.bin", At("mods"), "a");

        Assert.False(result.IsSuccess);
        Assert.Empty(Directory.GetFileSystemEntries(At("mods")));
        Assert.Equal("content", Read("capture/a.bin"));
    }

    private CapturedFileService Captured(IMoveSteps steps) => new(_memory, new MockLogService(), new FileMover(steps));

    private Task<DispositionOutcome> ApplyAsync(IMoveSteps steps)
    {
        _memory.LoadAsync(1).Returns(new FileDecisionSet([new FileDecision("a.bin", FileDisposition.Capture)]));
        var applier = new DispositionApplier(_memory, new MockLogService(), new FileMover(steps));
        return applier.ApplyAsync(1, At("game"), At("capture"), [new AppearedFile("a.bin", 1)]);
    }

    private string At(string relative) => Path.Combine(_root, relative);

    private string Read(string relative) => File.ReadAllText(At(relative));

    private void Write(string relative, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(relative))!);
        File.WriteAllText(At(relative), content);
    }
}
