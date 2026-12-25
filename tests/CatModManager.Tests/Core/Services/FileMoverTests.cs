using System;
using System.IO;
using System.Linq;
using CatModManager.Tests.Support;
using CatModManager.VirtualFileSystem;
using Xunit;

namespace CatModManager.Tests.Core.Services;

[Integration]
public sealed class FileMoverTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CMM_Mover_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public void ACopyThatFailsHalfWayLeavesTheDestinationAsItWas()
    {
        var source = Write("game/a.bin", "new content");
        var destination = Write("capture/a.bin", "good capture");

        Assert.Throws<IOException>(() => FillingUpAt("a.bin").Move(source, destination, overwrite: true));

        Assert.Equal("good capture", File.ReadAllText(destination));
        Assert.Equal("new content", File.ReadAllText(source));
        Assert.Equal(["a.bin"], Names("capture"));
    }

    [Fact]
    public void ACopyThatFailsHalfWayLeavesNothingWhereThereWasNothing()
    {
        var source = Write("game/a.bin", "new content");
        Directory.CreateDirectory(At("capture"));

        Assert.Throws<IOException>(() => FillingUpAt("a.bin").Move(source, At("capture/a.bin")));

        Assert.Empty(Names("capture"));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void AFolderThatFailsHalfWayStaysWhereItWas()
    {
        Write("game/saves/one.sav", "one");
        Write("game/saves/deep/two.sav", "two");
        Directory.CreateDirectory(At("mod"));

        Assert.Throws<IOException>(() => FillingUpAt("two.sav").Move(At("game/saves"), At("mod/saves")));

        Assert.Empty(Names("mod"));
        Assert.Equal("one", File.ReadAllText(At("game/saves/one.sav")));
        Assert.Equal("two", File.ReadAllText(At("game/saves/deep/two.sav")));
    }

    [Fact]
    public void AcrossFilesystemsTheFileArrivesWholeWithItsTime()
    {
        var source = Write("game/a.bin", "content");
        var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, written);
        var destination = Write("capture/a.bin", "older");

        var gone = new FileMover(new CrossDeviceSteps()).Move(source, destination, overwrite: true);

        Assert.True(gone);
        Assert.False(File.Exists(source));
        Assert.Equal("content", File.ReadAllText(destination));
        Assert.Equal(written, File.GetLastWriteTimeUtc(destination));
        Assert.Equal(["a.bin"], Names("capture"));
    }

    [Fact]
    public void ASourceThatCannotBeDeletedIsSaidToBeStillThere()
    {
        var source = Write("game/a.bin", "content");
        Directory.CreateDirectory(At("capture"));

        var gone = new FileMover(new CrossDeviceSteps { SourceCannotBeDeleted = true })
            .Move(source, At("capture/a.bin"));

        Assert.False(gone);
        Assert.Equal("content", File.ReadAllText(source));
        Assert.Equal("content", File.ReadAllText(At("capture/a.bin")));
    }

    [Fact]
    public void OnOneFilesystemTheFileIsRenamedOverTheOldOne()
    {
        var source = Write("game/[overwrite] Default \u2014 data.bin", "content");
        var destination = Write("capture/a.bin", "older");

        Assert.True(new FileMover().Move(source, destination, overwrite: true));

        Assert.False(File.Exists(source));
        Assert.Equal("content", File.ReadAllText(destination));
    }

    private static FileMover FillingUpAt(string name) => new(new CrossDeviceSteps { FillsUpAt = name });

    private string At(string relative) => Path.Combine(_root, relative);

    private string[] Names(string folder) =>
        Directory.GetFileSystemEntries(At(folder)).Select(p => Path.GetFileName(p)).ToArray();

    private string Write(string relative, string content)
    {
        var path = At(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }
}
