using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.Core.Recipes;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Recipes;

[Integration]
public sealed class ChangedByHandTests : IDisposable
{
    private readonly string _mod = Directory.CreateTempSubdirectory("cmm-changed-").FullName;

    public void Dispose() => Directory.Delete(_mod, true);

    [Fact]
    public void AModAsItsInstallLeftItHasNoChanges()
    {
        var data = Installed("a.txt", "sub/b.txt");

        var changes = ChangedByHand.Of(_mod, [data]);

        Assert.False(changes!.Any);
    }

    [Fact]
    public void FilesAddedMissingAndModifiedAreNamed()
    {
        var data = Installed("kept", "gone", "sub/edited", "sub/retouched");
        Write("new/one", "by hand");
        File.Delete(Full("gone"));
        Write("sub/edited", "a longer text");
        File.SetLastWriteTimeUtc(Full("sub/retouched"), DateTime.UtcNow.AddDays(1));

        var changes = ChangedByHand.Of(_mod, [data])!;

        Assert.Equal(["new/one"], changes.Added);
        Assert.Equal(["gone"], changes.Missing);
        Assert.Equal(["sub/edited", "sub/retouched"], changes.Modified);
    }

    [Fact]
    public void AJoinedPackageCountsAsInstalled()
    {
        var first = Installed("shared", "one");
        var second = Installed("shared", "two");

        Assert.False(ChangedByHand.Of(_mod, [first, second])!.Any);
    }

    [UnixFact("two spellings of one name are one file on Windows")]
    public void ASecondSpellingOfAnInstalledNameIsAnAddition()
    {
        var data = Installed("a.txt");
        Write("A.txt", "by hand");

        var changes = ChangedByHand.Of(_mod, [data])!;

        Assert.Single(changes.Added);
        Assert.Empty(changes.Missing);
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("unstamped")]
    [InlineData("half")]
    public void AModWithoutStampsCannotTell(string data)
    {
        var stamped = Installed("a");
        var unstamped = new InstallData { Result = stamped.Result };
        IReadOnlyList<InstallData> packages = data switch
        {
            "nothing" => [],
            "unstamped" => [unstamped],
            _ => [unstamped, stamped],
        };

        Assert.Null(ChangedByHand.Of(_mod, packages));
    }

    [Fact]
    public void AModWhoseFolderIsGoneCannotTell() =>
        Assert.Null(ChangedByHand.Of(Path.Combine(_mod, "gone"), [Installed("a")]));

    private InstallData Installed(params string[] paths) => new()
    {
        Result = [],
        Files = paths.Select(path =>
        {
            if (!File.Exists(Full(path))) Write(path, path);
            var file = new FileInfo(Full(path));
            return new InstalledFile(path.Replace('/', '\\'), file.Length, file.LastWriteTimeUtc.Ticks);
        }).ToList(),
    };

    private string Full(string path) => Path.Combine(_mod, path);

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!);
        File.WriteAllText(Full(path), text);
    }
}
